using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>The plan editor's wording.</summary>
public static class RebasePlanText
{
    public static string Title(string branch, RebaseRange? range) => range is null
        ? $"Edit commits on {branch}"
        : $"Edit commits on {branch} · {MergeMessages.Count(range.Commits.Count, "commit")} after {Short(range.StartId)}";

    /// <summary>"7 commits → 5 · 1 reworded · 2 squashed · 1 dropped · stops once to edit", or "No changes to the plan".</summary>
    public static string Summary(RebasePlanCounts counts, bool unchanged)
    {
        if (unchanged)
        {
            return "No changes to the plan";
        }

        var parts = new List<string> { $"{MergeMessages.Count(counts.Before, "commit")} → {counts.After}" };
        if (counts.Reworded > 0)
        {
            parts.Add($"{counts.Reworded} reworded");
        }

        if (counts.Squashed > 0)
        {
            parts.Add($"{counts.Squashed} squashed");
        }

        if (counts.Dropped > 0)
        {
            parts.Add($"{counts.Dropped} dropped");
        }

        if (counts.EditStops > 0)
        {
            parts.Add(counts.EditStops == 1 ? "stops once to edit" : $"stops {counts.EditStops} times to edit");
        }

        return string.Join(" · ", parts);
    }

    public static string? Conflict(RebasePlanPreview? preview, int steps) => preview?.StopsAt is { } stop
        ? $"Stops at step {stop.Step} of {steps} ({stop.Commit.Subject}) with conflicts in {MergeMessages.Count(stop.Paths.Count, "file")}"
        : null;

    public static string? Pushed(RebasePlanPreview? preview, string? upstream) => preview is { Pushed: > 0 } && upstream is not null
        ? $"{preview.Pushed} of these commits {(preview.Pushed == 1 ? "is" : "are")} already on {upstream}. After rewriting them you will need to force push, and anyone who pulled them will have to recover."
        : null;

    /// <summary>What ends the Start after list.</summary>
    public static string? Limit(RebaseRange? range) => range?.Limit switch
    {
        RebaseRangeLimit.Merge => $"Older commits are behind a merge ({Short(range.LimitId)})",
        RebaseRangeLimit.Root => "The list ends at the first commit, which can't be rewritten",
        RebaseRangeLimit.Cap => $"The list stops {RebaseRangeRules.Cap} commits back",
        _ => null
    };

    public static string StartLabel(RebaseRangeCommit commit) => $"{commit.ShortId}  {commit.Subject}";

    /// <summary>The editor's label for the selected row's message.</summary>
    public static string EditorLabel(RebasePlanRowViewModel head, bool needsMessage, int folded) => (head.Action, needsMessage) switch
    {
        (RebaseAction.Drop, _) => $"Message of {head.ShortId} (dropped)",
        (_, true) when folded > 0 => $"Combined message of {head.ShortId} and {MergeMessages.Count(folded, "folded commit")}",
        (_, true) => $"New message for {head.ShortId}",
        _ => $"Message of {head.ShortId} (kept). Choose Reword to change it"
    };

    public static string Command(RebasePlanRequest request) =>
        "git rebase -i --no-rebase-merges" + (request.CanUpdateRefs ? " --no-update-refs" : string.Empty)
        + $" --no-autosquash {(request.AutoStash ? "--autostash" : "--no-autostash")} {Short(request.StartId)}";

    private static string Short(string? id) => id is { Length: >= 7 } ? id[..7] : id ?? "?";
}

/// <summary>What the command preview shows.</summary>
public sealed record RebasePlanRequest(string StartId, bool AutoStash, bool CanUpdateRefs);
