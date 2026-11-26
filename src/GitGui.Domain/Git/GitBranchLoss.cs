namespace GitGui.Domain.Git;

/// <summary>
/// The commits only one branch has: reachable from its tip and from no other local branch, remote branch, tag or HEAD.
/// Deleting the branch leaves them unreachable. <paramref name="Sample"/> is the newest few; <paramref name="Count"/> is all of them.
/// </summary>
public sealed record GitBranchLoss(int Count, IReadOnlyList<GitCommitSummary> Sample)
{
    /// <summary>How many commits a dialog lists before "and N more".</summary>
    public const int SampleSize = 10;

    public static GitBranchLoss None { get; } = new(0, []);

    public bool IsNone => Count == 0;

    /// <summary>The commits beyond <see cref="Sample"/>, for "and 12 more".</summary>
    public int More => Math.Max(0, Count - Sample.Count);
}
