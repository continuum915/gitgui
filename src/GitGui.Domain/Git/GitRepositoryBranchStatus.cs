namespace GitGui.Domain.Git;

public sealed record GitRepositoryBranchStatus(
    string Head,
    string? Upstream,
    int AheadBy,
    int BehindBy,
    bool IsUnborn = false)
{
    /// <summary>The commit HEAD points at; null on an unborn branch. A change here alone is a change in status.</summary>
    public string? HeadId { get; init; }

    /// <summary>HEAD points at a commit rather than a branch (porcelain reports "(detached)").</summary>
    public bool IsDetached => Head == "(detached)";

    public bool HasUpstream => !string.IsNullOrWhiteSpace(Upstream);
}
