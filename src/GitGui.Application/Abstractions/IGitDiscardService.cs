using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitDiscardService
{
    /// <summary>
    /// Backs up the current working tree and index so the changes can be recovered, then restores the
    /// given tracked files from the index. Nothing is discarded unless the backup succeeded.
    /// Returns the backup's short id.
    /// </summary>
    Task<string> DiscardAsync(
        string repositoryPath,
        IReadOnlyList<string> relativePaths,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the working tree and index (tracked files) as a stash with <paramref name="message"/>, without touching either,
    /// so a discard or hard reset can be undone, and returns its short id. Discard uses <see cref="GitStash.BackupMessage"/>.
    /// Throws when no backup could be made (also when there is nothing to back up); then nothing may be changed.
    /// </summary>
    Task<string> BackUpAsync(
        string repositoryPath,
        string message,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Discard all: backs up every change as a stash with <paramref name="message"/> (conflicted files as they are on disk,
    /// and untracked files too when they are deleted), then <c>git reset --hard HEAD</c>, and with
    /// <paramref name="includeUntracked"/> <c>git clean -fd</c> (ignored files stay). Works with conflicts, where
    /// <c>git stash create</c> refuses. Nothing is discarded unless the backup succeeded. Returns the backup's short id,
    /// or null when there was nothing to back up (only the index and conflict state were reset).
    /// </summary>
    Task<string?> DiscardAllAsync(
        string repositoryPath,
        bool includeUntracked,
        string message,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
