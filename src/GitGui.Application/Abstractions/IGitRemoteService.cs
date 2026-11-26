using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitRemoteService
{
    /// <summary>Names of the configured remotes (possibly none).</summary>
    Task<IReadOnlyList<string>> ListRemotesAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates remote-tracking refs from the branch's remote (or Git's default). Never prunes. Returns how many
    /// remote-tracking branches were added or moved.
    /// </summary>
    /// <remarks>
    /// Fetch, pull, push and force push run with <c>--progress</c> and report each progress line Git prints to
    /// <c>progress</c> (on a background thread; server phases carry the remote's name). A failure is a
    /// <see cref="GitCommandException"/> whose Details leave out the redrawn progress lines, and a stale lock file is
    /// named in <see cref="GitCommandException.LockPath"/>. A fetch (or Pull's fetch) that is cancelled removes the
    /// temporary pack files it left (<c>objects/pack/tmp_pack_*</c>) once Git has exited.
    /// </remarks>
    Task<int> FetchAsync(
        string repositoryPath,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches, then fast-forwards the current branch to its upstream. Never merges or rebases, whatever the
    /// user's pull.* configuration says. Returns true when HEAD moved, false when already up to date.
    /// The fast-forward's "Updating files" is reported as <c>Updating your files</c> with <see cref="GitProgress.ChangesFiles"/>.
    /// </summary>
    Task<bool> PullFastForwardAsync(
        string repositoryPath,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pushes one branch to an explicit remote branch. Never forces and never skips hooks; a remote that has
    /// newer commits rejects the push and nothing changes.
    /// </summary>
    Task PushAsync(
        string repositoryPath,
        GitPushTarget target,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>Runs <see cref="GitForcePush.Arguments"/>. A lease that no longer holds ("stale info") is a refusal.</summary>
    Task ForcePushAsync(
        string repositoryPath,
        GitForcePush push,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The commit a ref points at (e.g. <c>refs/remotes/origin/main</c>), or null when it does not exist.</summary>
    Task<string?> ReadRefAsync(
        string repositoryPath,
        string refName,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The commits on <paramref name="remoteRef"/> that HEAD does not have (<c>HEAD..remoteRef</c>), newest first, at most
    /// <paramref name="limit"/>, and how many there are in all: what a force push would remove from the remote.
    /// </summary>
    Task<(IReadOnlyList<GitCommitSummary> Commits, int Total)> ReadOverwrittenAsync(
        string repositoryPath,
        string remoteRef,
        int limit,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes <c>refs/heads/&lt;name&gt;</c> on <paramref name="remote"/> only while it is still at
    /// <paramref name="expectedTip"/>: <c>git push --progress --force-with-lease=refs/heads/&lt;name&gt;:&lt;tip&gt; --delete
    /// --end-of-options &lt;remote&gt; refs/heads/&lt;name&gt;</c>. Git removes the remote-tracking branch here on success.
    /// A remote that moved since the last fetch refuses it (<see cref="GitCommandException.IsStaleLease"/>); nothing changes.
    /// Progress, failures and lock files as for push.
    /// </summary>
    Task DeleteRemoteBranchAsync(
        string repositoryPath,
        string remote,
        string name,
        string expectedTip,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The branch <c>refs/remotes/&lt;remote&gt;/HEAD</c> points to ("main"), or null when it is not set here (a clone sets
    /// it; <c>git remote set-head</c> changes it).
    /// </summary>
    Task<string?> ReadDefaultBranchAsync(
        string repositoryPath,
        string remote,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
