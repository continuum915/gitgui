using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// What Remove lock file needs from the disk: the repository's Git folders, a file's age,
/// and the delete itself. The application decides whether a path may be removed; this adapter only does it.
/// </summary>
public interface IGitLockFileService
{
    /// <summary>
    /// The absolute paths of the repository's Git folder and its common folder (different in a linked worktree, where
    /// refs live in the main repository's folder). Lock files Git leaves are inside one of them.
    /// </summary>
    Task<IReadOnlyList<string>> GitFoldersAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>When the file was last written, or null when it does not exist.</summary>
    DateTimeOffset? LastWritten(string path);

    /// <summary>Deletes the file; a file that is already gone is not an error. Throws with a plain message when it cannot.</summary>
    Task DeleteAsync(string path, CancellationToken cancellationToken = default);
}
