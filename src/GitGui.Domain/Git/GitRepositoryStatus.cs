namespace GitGui.Domain.Git;

public sealed record GitRepositoryStatus(
    GitRepositoryBranchStatus Branch,
    IReadOnlyList<GitFileStatus> Files,
    bool HasConflicts,
    GitOperationKind InProgressOperation = GitOperationKind.None)
{
    /// <summary>Details of <see cref="InProgressOperation"/>; null when none is in progress or they were not read.</summary>
    public GitOperationProgress? Operation { get; init; }

    /// <summary>Value comparison; records compare list members by reference.</summary>
    public bool SameContentAs(GitRepositoryStatus other) =>
        Branch == other.Branch
        && HasConflicts == other.HasConflicts
        && InProgressOperation == other.InProgressOperation
        && Operation == other.Operation
        && Files.SequenceEqual(other.Files);
}
