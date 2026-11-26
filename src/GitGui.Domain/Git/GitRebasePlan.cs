namespace GitGui.Domain.Git;

/// <summary>What an interactive rebase does with one commit.</summary>
public enum RebaseAction
{
    /// <summary>Keep the commit as it is.</summary>
    Pick,

    /// <summary>Keep the changes, with <see cref="RebasePlanStep.Message"/> as the new message.</summary>
    Reword,

    /// <summary>Fold into the nearest kept row above; the group's message is the head's <see cref="RebasePlanStep.Message"/>.</summary>
    Squash,

    /// <summary>Fold into the nearest kept row above, keeping that row's message.</summary>
    Fixup,

    /// <summary>Stop after this commit so its files can be changed.</summary>
    Edit,

    /// <summary>Leave the commit out.</summary>
    Drop
}

/// <summary>
/// One row of a plan. <see cref="Message"/> is the new message of a reworded commit, or the combined message of a group
/// head that has squash rows folded into it; null keeps the commit's own message.
/// </summary>
public sealed record RebasePlanStep(string CommitId, RebaseAction Action, string? Message = null)
{
    public bool IsKept => Action != RebaseAction.Drop;

    public bool Folds => Action is RebaseAction.Squash or RebaseAction.Fixup;

    public string ShortId => CommitId.Length > 7 ? CommitId[..7] : CommitId;
}

/// <summary>
/// An interactive rebase of the commits after <see cref="StartId"/> up to <see cref="HeadId"/>, oldest first, in the order
/// Git replays them. <see cref="HeadId"/> lets a later run tell whether the branch moved.
/// </summary>
public sealed record RebasePlan(string StartId, string HeadId, IReadOnlyList<RebasePlanStep> Steps);

/// <summary>What a plan does, counted for the editor's summary line.</summary>
public sealed record RebasePlanCounts(int Before, int After)
{
    public int Reworded { get; init; }

    public int Squashed { get; init; }

    public int Dropped { get; init; }

    public int EditStops { get; init; }
}

/// <summary>A plan's rules: what folds into what, the combined message, whether anything changes.</summary>
public static class RebasePlanRules
{
    /// <summary>The index of the row <paramref name="index"/> folds into (the nearest kept non-folding row above), or -1.</summary>
    public static int FoldTarget(IReadOnlyList<RebasePlanStep> steps, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (steps[i].IsKept && !steps[i].Folds)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The rows folded into the group head at <paramref name="head"/>, in order.</summary>
    public static IReadOnlyList<int> FoldedInto(IReadOnlyList<RebasePlanStep> steps, int head)
    {
        List<int> folded = [];
        for (var i = head + 1; i < steps.Count; i++)
        {
            if (steps[i].Folds)
            {
                folded.Add(i);
            }
            else if (steps[i].IsKept)
            {
                break;
            }
        }

        return folded;
    }

    /// <summary>The group head at <paramref name="head"/> ends with a new message: it is reworded, or a squash row folds into it.</summary>
    public static bool NeedsMessage(IReadOnlyList<RebasePlanStep> steps, int head) =>
        steps[head].Action == RebaseAction.Reword || FoldedInto(steps, head).Any(i => steps[i].Action == RebaseAction.Squash);

    /// <summary>Why the plan can't run ("Nothing above to fold a1b2c3d into"), or null when it can.</summary>
    public static string? Problem(RebasePlan plan)
    {
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            if (plan.Steps[i].Folds && FoldTarget(plan.Steps, i) < 0)
            {
                return $"Nothing above to fold {plan.Steps[i].ShortId} into";
            }
        }

        if (!plan.Steps.Any(step => step.IsKept))
        {
            return "Every commit is dropped. Keep at least one";
        }

        return null;
    }

    /// <summary>Every row is a pick with its own message, in <paramref name="originalOrder"/> (oldest first).</summary>
    public static bool IsUnchanged(RebasePlan plan, IReadOnlyList<string> originalOrder) =>
        plan.Steps.Count == originalOrder.Count
        && plan.Steps.Select((step, i) => step.Action == RebaseAction.Pick && step.Message is null && step.CommitId == originalOrder[i]).All(same => same);

    /// <summary>The prefilled message of a squash group: each message trimmed, a blank line between them.</summary>
    public static string CombinedMessage(IEnumerable<string> messages) =>
        string.Join("\n\n", messages.Select(message => message.Trim()).Where(message => message.Length > 0));

    public static RebasePlanCounts Count(RebasePlan plan)
    {
        var steps = plan.Steps;
        return new RebasePlanCounts(steps.Count, steps.Count(step => step.IsKept && !step.Folds))
        {
            Reworded = steps.Count(step => step.Action == RebaseAction.Reword),
            Squashed = steps.Count(step => step.Folds),
            Dropped = steps.Count(step => step.Action == RebaseAction.Drop),
            EditStops = steps.Count(step => step.Action == RebaseAction.Edit)
        };
    }
}
