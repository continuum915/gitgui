using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitCommitService
{
    /// <summary>The author identity Git would use, or null when none is configured.</summary>
    Task<string?> ReadAuthorIdentityAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>Commits the index only, running normal hooks and signing configuration.</summary>
    Task<GitCommitResult> CommitAsync(
        string repositoryPath,
        string summary,
        string body,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the last commit with one holding the index and this message (<c>git commit --amend</c>). The author and
    /// author date are kept; hooks and signing run as configured.
    /// </summary>
    Task<GitCommitResult> AmendAsync(
        string repositoryPath,
        string summary,
        string body,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The commit HEAD points at, or null on a branch with no commits yet.</summary>
    Task<GitLastCommit?> ReadLastCommitAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The remote-tracking branches ("origin/main") that contain HEAD, i.e. where it has been pushed.</summary>
    Task<IReadOnlyList<string>> ReadRemoteBranchesWithHeadAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
