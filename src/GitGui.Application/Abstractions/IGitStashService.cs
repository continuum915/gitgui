using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>Reads the stash list. Nothing here changes the repository; a stash's files are read through <see cref="IGitHistoryService"/>.</summary>
public interface IGitStashService
{
    /// <summary>The stashes, newest first. Empty when there are none or the repository has no commits.</summary>
    Task<IReadOnlyList<GitStash>> ListAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
