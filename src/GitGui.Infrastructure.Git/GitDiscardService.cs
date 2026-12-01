using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitDiscardService : IGitDiscardService
{
    private readonly IGitProcessRunner _processRunner;

    public GitDiscardService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<string> DiscardAsync(
        string repositoryPath,
        IReadOnlyList<string> relativePaths,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var backup = await BackUpAsync(repositoryPath, GitStash.BackupMessage, executable, cancellationToken);

        foreach (var batch in PathBatcher.Batch(relativePaths))
        {
            // Restores the working tree from the index, so anything staged for the same file is kept.
            var result = await RunAsync(repositoryPath, executable, ["--literal-pathspecs", "restore", "--", .. batch], cancellationToken);
            result.EnsureSuccess($"Unable to discard the changes. Your backup is {backup} (git stash apply {backup}).");
        }

        return backup;
    }

    // stash create snapshots the tracked working tree and index without touching either; stash store makes the
    // snapshot reachable from the stash list so it is not garbage collected. No backup means no discard.
    public async Task<string> BackUpAsync(string repositoryPath, string message, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var created = await RunAsync(repositoryPath, executable, ["stash", "create"], cancellationToken);
        created.EnsureSuccess("Nothing was changed because a backup could not be made.");
        var id = created.StandardOutput.Trim();
        if (id.Length == 0)
        {
            throw new InvalidOperationException("Nothing was changed because there was nothing to back up (or the repository has no commits yet).");
        }

        var stored = await RunAsync(repositoryPath, executable, ["stash", "store", "-m", message, id], cancellationToken);
        stored.EnsureSuccess("Nothing was changed because the backup could not be saved.");
        return id[..Math.Min(10, id.Length)];
    }

    public async Task<string?> DiscardAllAsync(
        string repositoryPath,
        bool includeUntracked,
        string message,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var backup = await BackUpAllAsync(repositoryPath, includeUntracked, message, executable, cancellationToken);
        var again = backup is null ? string.Empty : $" Your backup is {backup} (git stash apply {backup}).";

        var reset = await RunAsync(repositoryPath, executable, ["reset", "--hard", "--quiet", "HEAD"], cancellationToken);
        reset.EnsureSuccess("Unable to discard the changes." + again);
        if (includeUntracked)
        {
            var clean = await RunAsync(repositoryPath, executable, ["clean", "-f", "-d", "--quiet"], cancellationToken);
            clean.EnsureSuccess("Tracked changes were discarded, but the untracked files could not all be deleted." + again);
        }

        return backup;
    }

    // A stash-like commit made by hand, because stash create refuses while files are conflicted: a copy of the index
    // takes every tracked file as it is on disk (conflicted ones resolved to their working text, markers and all), and
    // untracked files too when they will be deleted. Its parents are HEAD and an "index" commit of HEAD's tree, which is
    // what git stash store accepts; git stash apply then puts the files back as unstaged changes. The real index and
    // working tree are not touched. Null when nothing differs from HEAD.
    private async Task<string?> BackUpAllAsync(string root, bool includeUntracked, string message, GitExecutableInfo executable, CancellationToken token)
    {
        var located = await RunAsync(root, executable, ["rev-parse", "HEAD", "HEAD^{tree}", "--git-path", "index"], token);
        var lines = located.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (located.ExitCode != 0 || lines.Length != 3)
        {
            throw new InvalidOperationException("Nothing was changed because a backup could not be made (the repository has no commits yet?).");
        }

        var (head, headTree, index) = (lines[0], lines[1], Path.GetFullPath(lines[2], root));
        var copy = Path.Combine(Path.GetTempPath(), $"gitgui-backup-{Guid.NewGuid():N}.index");
        try
        {
            if (File.Exists(index))
            {
                File.Copy(index, copy);
            }

            var environment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = copy };
            var added = await _processRunner.RunWithEnvironmentAsync(executable.ExecutablePath, root, ["add", includeUntracked ? "--all" : "--update", "--", "."], environment, token);
            added.EnsureSuccess("Nothing was changed because a backup could not be made.");
            var written = await _processRunner.RunWithEnvironmentAsync(executable.ExecutablePath, root, ["write-tree"], environment, token);
            written.EnsureSuccess("Nothing was changed because a backup could not be made.");
            var tree = written.StandardOutput.Trim();
            if (tree == headTree)
            {
                return null;
            }

            var indexCommit = await CommitTreeAsync(root, executable, headTree, [head], $"index on {head[..Math.Min(7, head.Length)]}", token);
            var stash = await CommitTreeAsync(root, executable, tree, [head, indexCommit], message, token);
            var stored = await RunAsync(root, executable, ["stash", "store", "-m", message, stash], token);
            stored.EnsureSuccess("Nothing was changed because the backup could not be saved.");
            return stash[..Math.Min(10, stash.Length)];
        }
        finally
        {
            TryDelete(copy);
        }
    }

    private async Task<string> CommitTreeAsync(string root, GitExecutableInfo executable, string tree, IReadOnlyList<string> parents, string message, CancellationToken token)
    {
        var made = await RunAsync(root, executable, ["commit-tree", tree, .. parents.SelectMany(parent => new[] { "-p", parent }), "-m", message], token);
        made.EnsureSuccess("Nothing was changed because a backup could not be made.");
        return made.StandardOutput.Trim();
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
}
