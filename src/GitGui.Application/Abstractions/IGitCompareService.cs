using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// Reads two sides of one clone for Compare. Nothing here moves a ref or touches a real index or working tree: snapshots
/// use a temporary index, and the conflict check writes only unreferenced objects.
/// </summary>
public interface IGitCompareService
{
    /// <summary>
    /// The worktree at <paramref name="worktreePath"/> as HEAD's tree, or with <paramref name="includeUncommitted"/> as its
    /// files on disk (tracked, deleted, and untracked files that are not ignored). Throws a refusal when the folder is gone.
    /// </summary>
    Task<CompareSide> SnapshotAsync(
        string worktreePath,
        bool includeUncommitted,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The commit and tree <paramref name="fullRef"/> names. Throws a refusal when it names no commit.</summary>
    Task<CompareSide> ResolveAsync(
        string repositoryPath,
        string fullRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The merge base of the two commits and the ahead counts, or null when either is unborn or they share no history.</summary>
    Task<CompareBase?> MergeBaseAsync(
        string repositoryPath,
        string? headA,
        string? headB,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The files that differ from <paramref name="fromTree"/> to <paramref name="toTree"/>, with renames and line counts.</summary>
    Task<CompareFileList> ListAsync(
        string repositoryPath,
        string fromTree,
        string toTree,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>One file's diff from <paramref name="fromTree"/> to <paramref name="toTree"/>.</summary>
    Task<GitDiffContent> FileDiffAsync(
        string repositoryPath,
        string fromTree,
        string toTree,
        GitCommitFile file,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The files a merge of <paramref name="a"/> and <paramref name="b"/> would conflict in (<c>merge-tree --write-tree</c>, Git
    /// 2.38+). Not run when either side has no commit or the two share no history.
    /// </summary>
    Task<CompareConflicts> ConflictsAsync(
        string repositoryPath,
        CompareSide a,
        CompareSide b,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
