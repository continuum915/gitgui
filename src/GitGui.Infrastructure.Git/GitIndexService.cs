using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitIndexService : IGitIndexService
{
    private readonly IGitProcessRunner _processRunner;

    public GitIndexService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task StageAsync(
        string repositoryPath,
        IReadOnlyList<string> relativePaths,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        foreach (var batch in PathBatcher.Batch(relativePaths))
        {
            var result = await RunAsync(repositoryPath, executable, ["add", "--", .. batch], cancellationToken);
            result.EnsureSuccess("Unable to stage the selected file(s).");
        }
    }

    public async Task RemoveAsync(
        string repositoryPath,
        IReadOnlyList<string> relativePaths,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        foreach (var batch in PathBatcher.Batch(relativePaths))
        {
            var result = await RunAsync(repositoryPath, executable, ["rm", "--quiet", "--", .. batch], cancellationToken);
            result.EnsureSuccess("Unable to delete the selected file(s).");
        }
    }

    public async Task<IReadOnlyList<int>> FindConflictMarkersAsync(
        string repositoryPath,
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(relativePath, repositoryPath);
        if (!File.Exists(full) || new FileInfo(full).Length > ConflictMarkers.MaxBytes)
        {
            return [];
        }

        return ConflictMarkers.Find(await File.ReadAllLinesAsync(full, cancellationToken));
    }

    public async Task UnstageAsync(
        string repositoryPath,
        IReadOnlyList<string> relativePaths,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var hasCommits = await HasCommitsAsync(repositoryPath, executable, cancellationToken);

        foreach (var batch in PathBatcher.Batch(relativePaths))
        {
            // Before the first commit there is no HEAD to restore from; remove the entries from the index instead.
            IReadOnlyList<string> arguments = hasCommits
                ? ["restore", "--staged", "--", .. batch]
                : ["rm", "--cached", "--quiet", "--ignore-unmatch", "--", .. batch];

            var result = await RunAsync(repositoryPath, executable, arguments, cancellationToken);
            result.EnsureSuccess("Unable to unstage the selected file(s).");
        }
    }

    private async Task<bool> HasCommitsAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken);
        return result.ExitCode == 0;
    }

    // --literal-pathspecs makes every path an exact file name, never a glob or magic pathspec.
    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["--literal-pathspecs", .. arguments],
            cancellationToken);
}
