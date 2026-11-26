using System.Text;
using System.Text.RegularExpressions;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Interactive rebase of the current branch: the plan is written as Git's todo and
/// copied in by <c>GIT_SEQUENCE_EDITOR</c>, new messages are applied by the todo's own <c>exec git commit --amend -F</c>
/// lines, and <c>GIT_EDITOR=:</c> keeps Git from ever opening an editor.
/// </summary>
public sealed partial class GitInteractiveRebaseService : IGitInteractiveRebaseService
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IGitProcessRunner _processRunner;

    public GitInteractiveRebaseService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<RebaseRange> RangeAsync(string repositoryPath, string? startId, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var git = Git(repositoryPath, executable, cancellationToken);
        await RebaseMessageFolders.RemoveAsync(git);
        return await RebaseRangeReader.ReadAsync(git, startId is null ? null : RequireId(startId));
    }

    public Task<RebasePlanPreview> PreviewAsync(string repositoryPath, RebasePlan plan, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        RebasePlanSimulator.ReadAsync(Git(repositoryPath, executable, cancellationToken), Checked(plan));

    public async Task<RebaseResult> RunAsync(string repositoryPath, RebasePlan plan, bool autoStash, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var git = Git(repositoryPath, executable, cancellationToken);
        Checked(plan);
        if (RebasePlanRules.Problem(plan) is { } problem)
        {
            throw new GitCommandException(problem + ". Nothing was changed.", new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
        }

        var head = await git.CommitIdAsync("HEAD");
        if (head != plan.HeadId)
        {
            throw new GitCommandException("The branch changed since the plan was read. Reload the plan. Nothing was changed.", new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
        }

        var original = await RebasePlanSimulator.OriginalOrderAsync(git, plan);
        var (_, pushed) = await RebasePlanSimulator.RewrittenAsync(git, plan, original);
        var before = new RebaseOutcomeReader.Before(head, -1, await git.CommitIdAsync("refs/stash"), plan.Steps.Count)
        {
            AutoStash = autoStash,
            RewritesUpstream = pushed > 0
        };

        var folder = await RebaseMessageFolders.CreateAsync(git);
        var todo = await WriteAsync(plan, folder, cancellationToken);
        List<string> arguments = ["rebase", "-i", "--no-rebase-merges"];
        if (GitRebaseSupport.CanUpdateRefs(executable.Version))
        {
            arguments.Add("--no-update-refs");
        }

        arguments.AddRange(["--no-autosquash", autoStash ? "--autostash" : "--no-autostash", plan.StartId]);
        var environment = new Dictionary<string, string>
        {
            ["GIT_SEQUENCE_EDITOR"] = "cp " + Quote(todo),
            ["GIT_EDITOR"] = ":"
        };
        var result = await _processRunner.RunWithEnvironmentAsync(executable.ExecutablePath, repositoryPath, arguments, environment, cancellationToken);
        return await RebaseOutcomeReader.ClassifyAsync(git, before, result, "rewrite the commits");
    }

    private RebaseGit Git(string root, GitExecutableInfo executable, CancellationToken token) => new(_processRunner, root, executable, token);

    /// <summary>Writes the todo and its message files into <paramref name="folder"/>; returns the todo's path.</summary>
    private static async Task<string> WriteAsync(RebasePlan plan, string folder, CancellationToken token)
    {
        var written = RebaseTodo.Write(plan, folder);
        foreach (var message in written.Messages)
        {
            await File.WriteAllTextAsync(message.Path, message.Message.Replace("\r", string.Empty, StringComparison.Ordinal) + "\n", Utf8, token);
        }

        var todo = Path.Combine(folder, "todo");
        await File.WriteAllTextAsync(todo, written.Todo, Utf8, token);
        return todo.Replace('\\', '/');
    }

    private static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>Every id in the plan is a full object id, so none can be read as an option or a revision expression.</summary>
    private static RebasePlan Checked(RebasePlan plan)
    {
        RequireId(plan.StartId);
        RequireId(plan.HeadId);
        foreach (var step in plan.Steps)
        {
            RequireId(step.CommitId);
        }

        return plan;
    }

    private static string RequireId(string id) =>
        ObjectId().IsMatch(id) ? id : throw new ArgumentException($"'{id}' is not a full commit id.", nameof(id));

    [GeneratedRegex("^(?:[0-9a-f]{40}|[0-9a-f]{64})$", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectId();
}
