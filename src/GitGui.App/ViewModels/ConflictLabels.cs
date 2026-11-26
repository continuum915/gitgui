using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// How the two sides of a conflict are named for the operation that stopped. Git's stage 2
/// ("ours") is on the left, stage 3 ("theirs") on the right; during a rebase "ours" is the branch being rebased onto.
/// </summary>
public sealed record ConflictLabels(string OursKey, string OursDetail, string TheirsKey, string TheirsDetail)
{
    public static ConflictLabels Default { get; } = new("CURRENT", string.Empty, "INCOMING", string.Empty);

    public static ConflictLabels From(GitRepositoryStatus? status)
    {
        if (status is null)
        {
            return Default;
        }

        var branch = status.Branch.IsDetached ? "detached HEAD" : status.Branch.Head;
        var operation = status.Operation;
        var commit = Commit(operation);
        return operation?.Kind switch
        {
            GitOperationKind.Merge => new("CURRENT", branch, "INCOMING", operation.Source ?? string.Empty),
            GitOperationKind.Rebase => new("ONTO", operation.Onto ?? string.Empty, "YOUR COMMIT", commit),
            GitOperationKind.CherryPick => new("CURRENT", branch, "PICKED", commit),
            GitOperationKind.Revert => new("CURRENT", branch, "REVERT OF", commit),
            _ => new("CURRENT", branch, "STASHED", string.Empty)
        };
    }

    /// <summary>"current", "incoming", "onto", "your commit": the side as named in buttons ("Use onto").</summary>
    public string Ours => OursKey.ToLowerInvariant();

    public string Theirs => TheirsKey.ToLowerInvariant();

    /// <summary>The labels Save writes after the markers of regions left open, so other tools show the same names.</summary>
    public ConflictMarkerLabels Markers =>
        new(Join(OursKey, OursDetail), "BASE", Join(TheirsKey, TheirsDetail));

    private static string Commit(GitOperationProgress? operation)
    {
        var id = operation?.CurrentCommitId is { Length: >= 7 } full ? full[..7] : operation?.Source ?? string.Empty;
        return string.Join(' ', new[] { id, operation?.CurrentSubject }.Where(part => !string.IsNullOrEmpty(part)));
    }

    private static string Join(string key, string detail) => detail.Length == 0 ? key : $"{key} {detail}";
}

/// <summary>Accessible names for one region card's controls, unique per region ("Use current in conflict 2").</summary>
public sealed record ConflictRegionNames(int Index, ConflictLabels Labels)
{
    public string UseOurs => $"Use {Labels.Ours} in conflict {Index}";

    public string UseTheirs => $"Use {Labels.Theirs} in conflict {Index}";

    public string UseBoth => $"Use both in conflict {Index}";

    public string UseBothTheirsFirst => $"Both, {Labels.Theirs} first in conflict {Index}";

    public string Edit => $"Edit conflict {Index}";

    public string Undo => $"Undo conflict {Index}";

    public string Result => $"Result of conflict {Index}";

    public string Replace => $"Replace the edit in conflict {Index}";

    public string KeepEdits => $"Keep my edits in conflict {Index}";
}
