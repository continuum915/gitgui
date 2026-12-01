using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// What each side of a conflict is, in plain words, for the operation that stopped. Git's stage 2 ("ours") is on the
/// left, stage 3 ("theirs") on the right. Each side has a role (the column header, "YOUR EDITS"), the actual branch,
/// commit or stash it came from (<c>Detail</c>), and the role as buttons and sentences say it ("Use your edits"). Git's
/// "ours"/"theirs", and "current"/"incoming", are never shown: during a rebase "ours" is the upstream, and after a pull
/// re-applies your stash "current" is what was pulled.
/// </summary>
public sealed record ConflictLabels(ConflictSideLabel Left, ConflictSideLabel Right)
{
    /// <summary>Conflicts with nothing in progress and nothing more known: committed code against uncommitted edits.</summary>
    public static ConflictLabels Default { get; } = Of(("COMMITTED", string.Empty, "committed"), ("YOUR EDITS", string.Empty, "your edits"));

    /// <summary>"PULLED", "YOUR BRANCH": the left side's column header.</summary>
    public string OursKey => Left.Key;

    /// <summary>"origin/master · 10 new commits": the branch, commit or stash the left side came from.</summary>
    public string OursDetail => Left.Detail;

    public string TheirsKey => Right.Key;

    public string TheirsDetail => Right.Detail;

    public static ConflictLabels From(GitRepositoryStatus? status)
    {
        if (status is null)
        {
            return Default;
        }

        var branch = Branch(status.Branch);
        var operation = status.Operation;
        var commit = Commit(operation);
        return operation?.Kind switch
        {
            GitOperationKind.Merge => Of(("YOUR BRANCH", branch, "your branch"), ("MERGING IN", operation.Source ?? string.Empty, "merged branch")),
            GitOperationKind.Rebase => Of(("UPSTREAM", operation.Onto ?? string.Empty, "upstream"), ("YOUR COMMIT", commit, "your commit")),
            GitOperationKind.CherryPick => Of(("YOUR BRANCH", branch, "your branch"), ("PICKED COMMIT", commit, "picked commit")),
            GitOperationKind.Revert => Of(("YOUR BRANCH", branch, "your branch"), ("REVERT", commit.Length > 0 ? $"undoes {commit}" : string.Empty, "revert")),
            _ => Uncommitted(status, branch)
        };
    }

    /// <summary>"your edits", "pulled", "your branch": the side as buttons and sentences name it ("Use your edits").</summary>
    public string Ours => Left.Name;

    public string Theirs => Right.Name;

    /// <summary>"PULLED origin/master · 10 new commits": the role and where it came from, for tooltips and markers.</summary>
    public string OursFull => Left.Full;

    public string TheirsFull => Right.Full;

    /// <summary>The labels Save writes after the markers of regions left open, so other tools show the same names.</summary>
    public ConflictMarkerLabels Markers => new(OursFull, "BASE", TheirsFull);

    // Uncommitted changes put back on top of HEAD. After a pull's automatic stash, the left side is what was pulled.
    private static ConflictLabels Uncommitted(GitRepositoryStatus status, string branch)
    {
        var uncommitted = status.Uncommitted ?? GitUncommittedConflict.WithoutStash;
        var stash = uncommitted.HasStash ? "stash@{0}" : "uncommitted";
        var gained = uncommitted.NewCommits switch
        {
            <= 0 => null,
            1 => "1 new commit",
            var count => $"{count} new commits"
        };
        if (uncommitted.IsAutostash)
        {
            var from = status.Branch is { HasUpstream: true, Upstream: { Length: > 0 } upstream } ? upstream : branch;
            return Of(("PULLED", Detail(from, gained), "pulled"), ("YOUR EDITS", stash, "your edits"));
        }

        return Of(("COMMITTED", Detail(branch, gained), "committed"), ("YOUR EDITS", stash, "your edits"));
    }

    private static string Branch(GitRepositoryBranchStatus branch) => branch.IsDetached ? "detached HEAD" : branch.Head;

    private static string Detail(string name, string? extra) => extra is null ? name : $"{name} · {extra}";

    private static string Commit(GitOperationProgress? operation)
    {
        var id = operation?.CurrentCommitId is { Length: >= 7 } full ? full[..7] : operation?.Source ?? string.Empty;
        return string.Join(' ', new[] { id, operation?.CurrentSubject }.Where(part => !string.IsNullOrEmpty(part)));
    }

    private static ConflictLabels Of((string Key, string Detail, string Name) left, (string Key, string Detail, string Name) right) =>
        new(new ConflictSideLabel(left.Key, left.Detail, left.Name), new ConflictSideLabel(right.Key, right.Detail, right.Name));
}

/// <summary>One side of a conflict: its role as a header ("YOUR EDITS"), where it came from ("stash@{0}"), and the role as buttons say it ("your edits").</summary>
public sealed record ConflictSideLabel(string Key, string Detail, string Name)
{
    public string Full => Detail.Length == 0 ? Key : $"{Key} {Detail}";
}

/// <summary>Accessible names for one region card's controls, unique per region ("Use your edits in conflict 2").</summary>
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

    public string KeepEdits => $"Keep what I typed in conflict {Index}";
}
