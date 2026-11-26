namespace GitGui.Domain.Git;

/// <summary>One commit of the current branch's first-parent line, as the plan editor shows it.</summary>
public sealed record RebaseRangeCommit(string Id, string Subject, string Message, string Author, DateTimeOffset Date)
{
    /// <summary>The commit is already on the branch's upstream; rewriting it means a force push.</summary>
    public bool Pushed { get; init; }

    public string ShortId => Id.Length > 7 ? Id[..7] : Id;
}

/// <summary>What stops the range from reaching further back.</summary>
public enum RebaseRangeLimit
{
    /// <summary>Not known (an empty range).</summary>
    None,

    /// <summary>A merge commit on the first-parent line: it can be the start, but nothing behind it can be rewritten.</summary>
    Merge,

    /// <summary>The root commit: it can be the start, but is never rewritten (<c>--root</c> is out of scope).</summary>
    Root,

    /// <summary>The 200-commit cap.</summary>
    Cap
}

/// <summary>
/// The commits after <see cref="StartId"/> up to <see cref="HeadId"/>, oldest first (<see cref="Commits"/>), and the
/// commits that may be chosen as the start instead, newest first (<see cref="Starts"/>; the current start is among them).
/// <see cref="Limit"/> and <see cref="LimitId"/> say what ends <see cref="Starts"/>. <see cref="DefaultReason"/> says why
/// the start was chosen when none was asked for ("Since it forked from origin/main", "The last 10 commits").
/// </summary>
public sealed record RebaseRange(string HeadId, string StartId, IReadOnlyList<RebaseRangeCommit> Commits, IReadOnlyList<RebaseRangeCommit> Starts)
{
    public RebaseRangeLimit Limit { get; init; }

    public string? LimitId { get; init; }

    public string? DefaultReason { get; init; }

    /// <summary>The branch's upstream ("origin/feature"), or null when it has none.</summary>
    public string? Upstream { get; init; }

    /// <summary>The ids of <see cref="Commits"/>, oldest first: the order a plan starts in.</summary>
    public IReadOnlyList<string> OriginalOrder => Commits.Select(commit => commit.Id).ToList();
}

/// <summary>
/// What a plan would do, read without moving any ref: where a simulated run first conflicts (<see cref="StopsAt"/>,
/// <see cref="RebaseStop.Step"/> 1-based among the plan's rows), or why there is no conflict preview.
/// <see cref="Rewritten"/> of the commits whose ids change are already on the upstream.
/// </summary>
public sealed record RebasePlanPreview(RebaseStop? StopsAt, string? UnknownReason)
{
    public int Rewritten { get; init; }

    public int Pushed { get; init; }
}

/// <summary>Interactive rebase limits.</summary>
public static class RebaseRangeRules
{
    /// <summary>How many commits back the Start after picker reaches.</summary>
    public const int Cap = 200;

    /// <summary>The fallback range when no fork point is found.</summary>
    public const int FallbackCount = 10;

    /// <summary>
    /// The first row whose commit changes (any action but a pick with its own message, or a different commit in that
    /// position); every commit from there on gets a new id. -1 when nothing changes.
    /// </summary>
    public static int FirstChanged(RebasePlan plan, IReadOnlyList<string> originalOrder)
    {
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            if (i >= originalOrder.Count || step.Action != RebaseAction.Pick || step.Message is not null || step.CommitId != originalOrder[i])
            {
                return i;
            }
        }

        return plan.Steps.Count < originalOrder.Count ? plan.Steps.Count : -1;
    }
}
