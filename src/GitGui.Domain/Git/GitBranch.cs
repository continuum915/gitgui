namespace GitGui.Domain.Git;

/// <summary>A local or remote-tracking branch with its tip and, for local branches, its upstream relationship.</summary>
/// <param name="Name">Short name without the refs/heads/ or refs/remotes/ prefix (remote names keep the remote: origin/main).</param>
/// <param name="FullRef">The complete ref name.</param>
/// <param name="TipId">Full object id of the branch tip.</param>
public sealed record GitBranch(string Name, string FullRef, string TipId)
{
    public bool IsRemote { get; init; }

    /// <summary>The remote a remote-tracking branch belongs to ("origin", or "team/upstream"); null for local branches.</summary>
    public string? Remote { get; init; }

    /// <summary>The name without its remote: "feature/x" for origin/feature/x. A local branch's own name.</summary>
    public string ShortName => Remote is { } remote && Name.StartsWith(remote + "/", StringComparison.Ordinal) ? Name[(remote.Length + 1)..] : Name;

    /// <summary>This is the branch the open worktree has checked out.</summary>
    public bool IsCurrent { get; init; }

    public string TipSubject { get; init; } = string.Empty;

    /// <summary>Short name of the upstream, for local branches that track one.</summary>
    public string? Upstream { get; init; }

    public int Ahead { get; init; }

    public int Behind { get; init; }

    /// <summary>The upstream is configured but no longer exists on the remote.</summary>
    public bool UpstreamGone { get; init; }

    /// <summary>Root of ANOTHER worktree that has this branch checked out; null when none does.</summary>
    public string? WorktreePath { get; init; }

    public bool IsCheckedOutElsewhere => WorktreePath is not null;

    public string ShortTipId => TipId.Length <= 8 ? TipId : TipId[..8];
}
