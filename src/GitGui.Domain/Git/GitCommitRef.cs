namespace GitGui.Domain.Git;

public enum GitRefKind
{
    LocalBranch,
    RemoteBranch,
    Tag
}

/// <summary>A branch or tag pointing at a commit. <see cref="IsHead"/> marks the checked-out branch.</summary>
public sealed record GitCommitRef(string Name, GitRefKind Kind, bool IsHead = false);
