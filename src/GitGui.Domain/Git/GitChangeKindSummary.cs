namespace GitGui.Domain.Git;

public sealed record GitChangeKindSummary(
    int StagedCount,
    int UnstagedCount,
    int UntrackedCount,
    int ConflictCount);
