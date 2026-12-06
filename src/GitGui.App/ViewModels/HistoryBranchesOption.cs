using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One choice in History's Branches dropdown.</summary>
public sealed record HistoryBranchesOption(HistoryBranches Value, string Label)
{
    public static HistoryBranchesOption Current { get; } = new(HistoryBranches.Current, "Current branch");

    public static HistoryBranchesOption All { get; } = new(HistoryBranches.All, "All branches");

    public static IReadOnlyList<HistoryBranchesOption> Choices { get; } = [Current, All];

    public override string ToString() => Label;
}
