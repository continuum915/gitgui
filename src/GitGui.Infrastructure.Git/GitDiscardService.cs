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

    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
}
