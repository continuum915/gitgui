using System.Globalization;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>The repository, executable and token of one rebase call, so the small reads stay one-liners.</summary>
internal sealed class RebaseGit(IGitProcessRunner runner, string root, GitExecutableInfo executable, CancellationToken token)
{
    // ":" is Git's own "no editor": the prepared message is kept, whatever core.editor or a user GIT_EDITOR says.
    private static readonly IReadOnlyDictionary<string, string> NoEditor = new Dictionary<string, string> { ["GIT_EDITOR"] = ":" };

    public GitExecutableInfo Executable => executable;

    public Task<GitCommandResult> RunAsync(IReadOnlyList<string> arguments) =>
        runner.RunAsync(executable.ExecutablePath, root, arguments, token);

    /// <summary>Runs with <c>GIT_EDITOR=:</c>, for commands that would otherwise open an editor on the commit message.</summary>
    public Task<GitCommandResult> RunWithoutEditorAsync(IReadOnlyList<string> arguments) =>
        runner.RunWithEnvironmentAsync(executable.ExecutablePath, root, arguments, NoEditor, token);

    public async Task<string?> CommitIdAsync(string name)
    {
        var result = await RunAsync(["rev-parse", "--verify", "--quiet", name + "^{commit}"]);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    public async Task<bool> IsAncestorAsync(string ancestor, string descendant)
    {
        var result = await RunAsync(["merge-base", "--is-ancestor", ancestor, descendant]);
        return result.ExitCode switch
        {
            0 => true,
            1 => false,
            _ => throw new GitCommandException("Git could not compare the branches.", result)
        };
    }

    /// <summary><c>git rev-list --count</c> with <paramref name="arguments"/>.</summary>
    public async Task<int> CountAsync(params string[] arguments)
    {
        var result = await RunAsync(["rev-list", "--count", .. arguments]);
        result.EnsureSuccess("Git could not count the commits to rebase.");
        return int.Parse(result.StandardOutput.Trim(), CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<string>> UnmergedPathsAsync()
    {
        var result = await RunAsync(["diff", "--name-only", "--diff-filter=U", "-z"]);
        return result.ExitCode == 0
            ? result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList()
            : [];
    }

    public async Task<string?> GitPathAsync(string name)
    {
        var result = await RunAsync(["rev-parse", "--git-path", name]);
        return result.ExitCode == 0 ? Path.GetFullPath(result.StandardOutput.Trim(), root) : null;
    }

    /// <summary>The paused rebase's state folder (<c>rebase-merge</c> or <c>rebase-apply</c>), or null when no rebase is paused.</summary>
    public async Task<string?> RebaseFolderAsync()
    {
        foreach (var name in new[] { "rebase-merge", "rebase-apply" })
        {
            if (await GitPathAsync(name) is { } path && Directory.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    public static string? ReadState(string folder, string name)
    {
        try
        {
            var path = Path.Combine(folder, name);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// The paused rebase's step and total: in plan terms from done/git-rebase-todo (the app's message lines are not
    /// steps), else msgnum/end (merge backend) or next/last (apply backend).
    /// </summary>
    public static (int Step, int Total) Progress(string folder) =>
        OperationFiles.PlanProgress(ReadState(folder, "done"), ReadState(folder, "git-rebase-todo")) is { } plan
            ? (plan.Step, plan.Total)
            : (OperationFiles.Number(ReadState(folder, "msgnum") ?? ReadState(folder, "next")),
               OperationFiles.Number(ReadState(folder, "end") ?? ReadState(folder, "last")));

    /// <summary>Before a Skip: removes the app's message line of the group being skipped (<see cref="RebaseTodo.WithoutSkippedMessage"/>).</summary>
    public static void DropSkippedMessage(string folder)
    {
        var todoPath = Path.Combine(folder, "git-rebase-todo");
        if (ReadState(folder, "done") is not { } done || !File.Exists(todoPath))
        {
            return;
        }

        if (RebaseTodo.WithoutSkippedMessage(done, File.ReadAllText(todoPath)) is { } todo)
        {
            File.WriteAllText(todoPath, todo, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }

    /// <summary>The upstream of <paramref name="branch"/> (empty for the current branch) as a full ref, or null when it has none.</summary>
    public async Task<string?> UpstreamAsync(string branch)
    {
        var result = await RunAsync(["rev-parse", "--verify", "--quiet", "--symbolic-full-name", branch + "@{upstream}"]);
        var name = result.StandardOutput.Trim();
        return result.ExitCode == 0 && name.StartsWith("refs/", StringComparison.Ordinal) ? name : null;
    }

    /// <summary>
    /// Whether rebasing <paramref name="head"/> onto <paramref name="onto"/> rewrites commits already on <paramref name="branch"/>'s
    /// upstream: some non-merge commit in <c>onto..head</c> is reachable from it.
    /// </summary>
    public async Task<bool> RewritesUpstreamAsync(string head, string onto, string branch)
    {
        if (await UpstreamAsync(branch) is not { } upstream)
        {
            return false;
        }

        var replayed = await CountAsync("--no-merges", head, "^" + onto);
        return replayed > 0 && await CountAsync("--no-merges", head, "^" + onto, "^" + upstream) < replayed;
    }

    /// <summary>The short name when it resolves to exactly <paramref name="fullRef"/> (no tag or other ref shadows it), else the full ref.</summary>
    public async Task<string> RefArgumentAsync(string fullRef)
    {
        if (MergeCommand.ShortName(fullRef) is not { } name)
        {
            return fullRef;
        }

        var resolved = await RunAsync(["rev-parse", "--verify", "--quiet", "--symbolic-full-name", name]);
        return resolved.ExitCode == 0 && resolved.StandardOutput.Trim() == fullRef ? name : fullRef;
    }

    /// <summary>HEAD and <paramref name="ontoRef"/> as commit ids; refused when HEAD is unborn or the ref names no commit.</summary>
    public async Task<RebaseCommits> ResolveAsync(string ontoRef)
    {
        // A ref starting with '-' would be read as an option by rev-parse (--end-of-options needs Git 2.24).
        if (ontoRef.Length == 0 || ontoRef.StartsWith('-'))
        {
            throw new ArgumentException("The rebase target must be a ref name such as refs/heads/main.", nameof(ontoRef));
        }

        var empty = new GitCommandResult(1, string.Empty, string.Empty);
        var head = await CommitIdAsync("HEAD")
            ?? throw new GitCommandException("This branch has no commits yet, so there is nothing to rebase.", empty, isRefusal: true);
        var onto = await CommitIdAsync(ontoRef)
            ?? throw new GitCommandException($"{ontoRef} no longer names a commit. Refresh and choose again.", empty, isRefusal: true);
        return new RebaseCommits(head, onto);
    }
}
