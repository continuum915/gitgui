using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>The disk behind Remove lock file: Git folders, files with their write times, and the deletes made.</summary>
internal sealed class FakeLockFiles : IGitLockFileService
{
    /// <summary>What <c>rev-parse --git-dir --git-common-dir</c> would print (relative to the root, like Git).</summary>
    public List<string> GitFolders { get; } = [".git"];

    /// <summary>Existing files by normalized path ("C:/repos/a/.git/index.lock").</summary>
    public Dictionary<string, DateTimeOffset> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Deleted { get; } = new();

    public Exception? DeleteFailure { get; set; }

    public Task<IReadOnlyList<string>> GitFoldersAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(GitFolders.ToArray());

    public DateTimeOffset? LastWritten(string path) => Files.TryGetValue(path, out var at) ? at : null;

    public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        if (DeleteFailure is not null)
        {
            throw DeleteFailure;
        }

        Files.Remove(path);
        Deleted.Add(path);
        return Task.CompletedTask;
    }
}
