namespace GitGui.Domain.Git;

public sealed record GitRepositoryStatus(
    GitRepositoryBranchStatus Branch,
    IReadOnlyList<GitFileStatus> Files,
    bool HasConflicts,
    GitOperationKind InProgressOperation = GitOperationKind.None)
{
    /// <summary>Details of <see cref="InProgressOperation"/>; null when none is in progress or they were not read.</summary>
    public GitOperationProgress? Operation { get; init; }

    /// <summary>
    /// Conflicts while no operation is in progress (uncommitted changes, usually a restored stash, clashed with HEAD),
    /// with the stash they most likely came from; null otherwise.
    /// </summary>
    public GitUncommittedConflict? Uncommitted { get; init; }

    /// <summary>Value comparison; records compare list members by reference.</summary>
    public bool SameContentAs(GitRepositoryStatus other) =>
        Branch == other.Branch
        && HasConflicts == other.HasConflicts
        && InProgressOperation == other.InProgressOperation
        && Operation == other.Operation
        && Uncommitted == other.Uncommitted
        && Files.SequenceEqual(other.Files);
}
