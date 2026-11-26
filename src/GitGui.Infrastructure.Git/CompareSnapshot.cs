using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Snapshots a worktree's files on disk as a tree without touching its index: the index is copied to a
/// temporary file in that worktree's own Git directory, so stat data is reused and a split index still finds its shared
/// file, then <c>add -A</c> and <c>write-tree</c> run against the copy. The copy is deleted whatever happens.
/// </summary>
internal sealed class CompareSnapshot(IGitProcessRunner runner, string worktree, GitExecutableInfo executable, CancellationToken token)
{
    public const string TemporaryPrefix = "gitgui-compare-";

    public async Task<CompareSide> ReadAsync(bool includeUncommitted)
    {
        if (!Directory.Exists(worktree))
        {
            throw new GitCommandException($"The folder {worktree} is gone.", new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
        }

        var head = await RevParseAsync("HEAD^{commit}");
        var headTree = head is null ? await EmptyTreeAsync() : (await RevParseAsync("HEAD^{tree}"))!;
        var operation = (await new GitOperationDetector(runner).DescribeAsync(worktree, executable, token)).Kind;
        if (!includeUncommitted)
        {
            return new CompareSide(headTree, head) { Operation = operation };
        }

        var tree = await WriteTreeAsync();
        var changed = tree == headTree ? 0 : await CountChangedAsync(headTree, tree);
        return new CompareSide(tree, head, changed) { Operation = operation };
    }

    private async Task<string> WriteTreeAsync()
    {
        var gitDir = await GitDirAsync();
        var temporary = Path.Combine(gitDir, $"{TemporaryPrefix}{Guid.NewGuid():N}.index");
        try
        {
            var index = await GitPathAsync("index");
            if (File.Exists(index))
            {
                File.Copy(index, temporary);
            }

            var environment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = temporary };
            var added = await runner.RunWithEnvironmentAsync(executable.ExecutablePath, worktree, ["add", "-A"], environment, token);
            added.EnsureSuccess("Git could not read the uncommitted changes.");
            var written = await runner.RunWithEnvironmentAsync(executable.ExecutablePath, worktree, ["write-tree"], environment, token);
            written.EnsureSuccess("Git could not snapshot the uncommitted changes.");
            return written.StandardOutput.Trim();
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private async Task<int> CountChangedAsync(string from, string to)
    {
        var result = await RunAsync(["diff-tree", "-r", "-z", "--name-only", "--no-renames", from, to]);
        result.EnsureSuccess("Git could not count the uncommitted changes.");
        return result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    private async Task<string?> RevParseAsync(string name)
    {
        var result = await RunAsync(["rev-parse", "--verify", "--quiet", name]);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private async Task<string> GitDirAsync()
    {
        var result = await RunAsync(["rev-parse", "--git-dir"]);
        result.EnsureSuccess("Git could not find the worktree's Git folder.");
        return Path.GetFullPath(result.StandardOutput.Trim(), worktree);
    }

    private async Task<string> GitPathAsync(string name)
    {
        var result = await RunAsync(["rev-parse", "--git-path", name]);
        result.EnsureSuccess("Git could not find the worktree's index.");
        return Path.GetFullPath(result.StandardOutput.Trim(), worktree);
    }

    private Task<string> EmptyTreeAsync() => CompareGit.EmptyTreeAsync(runner, worktree, executable, token);

    private Task<GitCommandResult> RunAsync(IReadOnlyList<string> arguments) =>
        runner.RunAsync(executable.ExecutablePath, worktree, arguments, token);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            File.Delete(path + ".lock");
        }
        catch (IOException)
        {
            // Best effort: an unreferenced file in the Git folder does no harm.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }
}
