namespace GitGui.Domain.Git;

/// <summary>The branch work lands in, such as origin/main: what a worktree's branch is measured against.</summary>
/// <param name="Ref">The full ref ("refs/remotes/origin/main", or "refs/heads/main" when no remote names one).</param>
/// <param name="Name">For display: "origin/main", or "main".</param>
/// <param name="LocalName">The branch name without its remote ("main"): the local branch that is the base's own.</param>
public sealed record GitBase(string Ref, string Name, string LocalName)
{
    /// <summary>A remote-tracking base is only as new as the last fetch.</summary>
    public bool IsRemote => Ref.StartsWith("refs/remotes/", StringComparison.Ordinal);
}

/// <summary>One branch measured against the base.</summary>
/// <param name="NotInBase">The branch's commits the base does not have (<c>base..branch</c>).</param>
/// <param name="BaseOnly">The base's commits the branch does not have (<c>branch..base</c>).</param>
public sealed record GitBaseDistance(int NotInBase, int BaseOnly)
{
    /// <summary><c>%(ahead-behind:&lt;base&gt;)</c> in <c>git for-each-ref</c>, which counts every branch in one call, arrived in Git 2.41.</summary>
    public static GitVersion OneCallMinimum { get; } = new(2, 41, 0);

    /// <summary>Everything on the branch is in the base.</summary>
    public bool IsMerged => NotInBase == 0;

    /// <summary>True when the Git version counts every branch in one call; an unreadable version is assumed new, as elsewhere.</summary>
    public static bool CanCountInOneCall(string? versionText) =>
        GitVersion.TryParse(versionText) is not { } found || found.CompareTo(OneCallMinimum) >= 0;
}

/// <summary>The base and each counted branch's distance from it, keyed by branch name ("feature/limits").</summary>
public sealed record GitBaseDistances(GitBase Base, IReadOnlyDictionary<string, GitBaseDistance> Branches)
{
    /// <summary>
    /// The distance to show for a worktree, or null when there is none to show: detached, bare or missing worktrees, the
    /// worktree on the base's own branch, and branches that were not counted (unborn, say).
    /// </summary>
    public GitBaseDistance? For(GitWorktree worktree) =>
        worktree is { Branch: { } branch, IsMissing: false, IsBare: false }
        && branch != Base.LocalName
        && Branches.TryGetValue(branch, out var distance)
            ? distance
            : null;
}
