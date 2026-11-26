using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>The disk side of Remove lock file: where the Git folders are, how old a file is, and the delete.</summary>
public sealed class GitLockFileService : IGitLockFileService
{
    private readonly IGitProcessRunner _runner;

    public GitLockFileService(IGitProcessRunner runner) => _runner = runner;

    public async Task<IReadOnlyList<string>> GitFoldersAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        // Both may be printed relative to the working directory.
        var result = await _runner.RunAsync(executable.ExecutablePath, repositoryPath, ["rev-parse", "--git-dir", "--git-common-dir"], cancellationToken);
        result.EnsureSuccess("Unable to find the repository's Git folder.");
        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => Path.GetFullPath(Path.Combine(repositoryPath, folder)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public DateTimeOffset? LastWritten(string path) =>
        File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero) : null;

    public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            File.Delete(path); // no error when it is already gone
            return Task.CompletedTask;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another program still has it open (Windows), or the folder is read-only.
            throw new InvalidOperationException($"The lock file could not be removed: {exception.Message} Close other Git programs and try again.", exception);
        }
    }
}
