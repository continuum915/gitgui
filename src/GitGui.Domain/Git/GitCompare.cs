namespace GitGui.Domain.Git;

/// <summary>What one side of a comparison is: a worktree of the open clone, or a branch.</summary>
public enum CompareSideKind
{
    Worktree,
    Branch
}

/// <summary>
/// One side the user chose. <see cref="Value"/> is the worktree's folder for <see cref="CompareSideKind.Worktree"/>, or a
/// full ref (<c>refs/heads/main</c>, <c>refs/remotes/origin/main</c>) for <see cref="CompareSideKind.Branch"/>.
/// </summary>
public sealed record CompareSideSpec(CompareSideKind Kind, string Value)
{
    public static CompareSideSpec Worktree(string path) => new(CompareSideKind.Worktree, path);

    public static CompareSideSpec Branch(string fullRef) => new(CompareSideKind.Branch, fullRef);

    public bool IsWorktree => Kind == CompareSideKind.Worktree;
}

/// <summary>
/// A side as read: the tree to compare, the commit it stands on (null on an unborn branch) and how many files differ from
/// that commit when uncommitted changes were included.
/// </summary>
public sealed record CompareSide(string TreeId, string? HeadId, int UncommittedCount = 0)
{
    public bool HasUncommitted => UncommittedCount > 0;

    /// <summary>A merge, rebase, cherry-pick or revert paused in a worktree side; <see cref="GitOperationKind.None"/> otherwise.</summary>
    public GitOperationKind Operation { get; init; }
}

/// <summary>Where the two sides' commits forked, and how many commits each has since.</summary>
public sealed record CompareBase(string BaseId, int AheadA, int AheadB);

/// <summary>Which pair of trees the file list shows.</summary>
public enum CompareView
{
    /// <summary>A's tree against B's.</summary>
    AB,

    /// <summary>The merge base against A.</summary>
    ASinceBase,

    /// <summary>The merge base against B.</summary>
    BSinceBase
}

/// <summary>Files that differ between two trees, capped; <see cref="Total"/> is how many there were before the cap.</summary>
public sealed record CompareFileList(IReadOnlyList<GitCommitFile> Files, int Total)
{
    public static CompareFileList Empty { get; } = new([], 0);

    public int Hidden => Total - Files.Count;
}

/// <summary>Whether the conflict check ran.</summary>
public enum CompareConflictCheck
{
    Done,
    TooOldGit,
    NoBase
}

/// <summary>The files a merge of the two sides would leave conflicted (empty when the check did not run).</summary>
public sealed record CompareConflicts(CompareConflictCheck Check, IReadOnlyList<string> Paths)
{
    public static CompareConflicts NotRun(CompareConflictCheck reason) => new(reason, []);
}

/// <summary>Compare features that depend on the Git version. A version that cannot be read is assumed new enough.</summary>
public static class GitCompareSupport
{
    /// <summary><c>git merge-tree --write-tree</c> (the conflict check) arrived in Git 2.38.</summary>
    public static GitVersion ConflictCheckMinimum { get; } = new(2, 38, 0);

    /// <summary>The file list stops here, as History's does.</summary>
    public const int MaxFiles = 500;

    public static bool CanCheckConflicts(string? versionText) =>
        GitVersion.TryParse(versionText) is not { } found || found.CompareTo(ConflictCheckMinimum) >= 0;
}
