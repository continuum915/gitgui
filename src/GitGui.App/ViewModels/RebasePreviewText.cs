using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One commit row in the rebase dialog's list ("a1b2c3d  Fix the parser").</summary>
public sealed record RebaseCommitRow(string ShortId, string Subject);

/// <summary>The rebase dialog's preview lines for a preview.</summary>
public static class RebasePreviewText
{
    /// <summary>At most this many commits are listed; the rest are counted.</summary>
    public const int CommitLimit = 50;

    public static string Line(RebasePreview preview, string current, string onto) => preview.Kind switch
    {
        RebasePreviewKind.UpToDate => $"Already up to date: {current} contains {onto}.",
        RebasePreviewKind.FastForward => $"Fast-forward · {MergeMessages.Count(preview.FastForwardCount, "commit")}",
        _ => $"Replays {MergeMessages.Count(preview.Commits.Count, "commit")} onto {onto}"
    };

    /// <summary>The commits to replay, capped at <see cref="CommitLimit"/>.</summary>
    public static IReadOnlyList<RebaseCommitRow> Rows(RebasePreview preview) =>
        preview.Commits.Take(CommitLimit).Select(commit => new RebaseCommitRow(commit.ShortId, commit.Subject)).ToList();

    /// <summary>"and N more" when the list is capped, else null.</summary>
    public static string? More(RebasePreview preview) =>
        preview.Commits.Count > CommitLimit ? $"and {preview.Commits.Count - CommitLimit} more" : null;

    /// <summary>Dropped and flattened commits, and why there is no conflict preview, when they apply.</summary>
    public static IReadOnlyList<string> Notes(RebasePreview preview, string onto)
    {
        var notes = new List<string>();
        if (preview.Dropped > 0)
        {
            notes.Add($"{Are(preview.Dropped, "commit")} already in {onto} and will be dropped");
        }

        if (preview.Flattened > 0)
        {
            notes.Add($"{MergeMessages.Count(preview.Flattened, "merge commit")} will be flattened");
        }

        if (preview.UnknownReason is { } reason)
        {
            notes.Add(reason);
        }

        return notes;
    }

    /// <summary>Where the simulated replay first stops, or null.</summary>
    public static string? Conflict(RebasePreview preview) => preview.StopsAt is { } stop
        ? $"Stops at commit {stop.Step} of {preview.Commits.Count} ({stop.Commit.Subject}) with conflicts in {MergeMessages.Count(stop.Paths.Count, "file")}. Later commits may conflict too, so this is at least one stop."
        : null;

    /// <summary>The conflicted paths of the first stop, with "and N more" past <see cref="MergePreviewText.PathLimit"/>.</summary>
    public static IReadOnlyList<string> Paths(RebasePreview preview)
    {
        var paths = preview.StopsAt?.Paths ?? [];
        return paths.Count <= MergePreviewText.PathLimit ? paths : [.. paths.Take(MergePreviewText.PathLimit), $"and {paths.Count - MergePreviewText.PathLimit} more"];
    }

    /// <summary>The pushed-commits warning, or null. It never blocks the rebase.</summary>
    public static string? Pushed(RebasePreview preview) => preview is { Pushed: > 0, Upstream: { } upstream }
        ? $"{preview.Pushed} of these commits {(preview.Pushed == 1 ? "is" : "are")} already on {upstream}. After rebasing you will need to force push, and anyone who pulled them will have to recover."
        : null;

    private static string Are(int count, string noun) => count == 1 ? $"1 {noun} is" : $"{count} {noun}s are";
}
