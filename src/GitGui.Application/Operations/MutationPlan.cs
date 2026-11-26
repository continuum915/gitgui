using GitGui.Application.Sessions;

namespace GitGui.Application.Operations;

/// <summary>One repository-changing action bound to the session and revision the user reviewed.</summary>
/// <param name="Precheck">Returns a refusal message for an unsupported state, or null to proceed.</param>
/// <param name="Write">Performs the change against the revalidated snapshot and returns a success message.</param>
public sealed record MutationPlan(
    string Operation,
    Guid SessionId,
    int Revision,
    Func<RepositorySnapshot, CancellationToken, Task<string?>> Precheck,
    Func<RepositorySnapshot, CancellationToken, Task<string>> Write)
{
    /// <summary>
    /// Time limit for this action, or null for the window's default; <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>
    /// for none (network operations: Cancel is always there).
    /// </summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// What a cancel by the user did to this action, asked once the work has stopped (e.g. from the last progress Git
    /// reported). Null keeps the generic "may or may not have been applied" text. A time limit or the window closing
    /// always gets the generic text.
    /// </summary>
    public Func<Interruption>? Interrupted { get; init; }

    /// <summary>
    /// True when the status may be re-read straight after a cancel (Git has exited by then), so the snapshot stays fresh
    /// and writes are not blocked. False marks the snapshot stale until a refresh.
    /// </summary>
    public bool ReReadAfterInterrupt { get; init; }
}

/// <summary>What a cancelled action tells the user: the warning, optional guidance for Details, and whether Fetch helps.</summary>
/// <param name="SuggestsFetch">True when fetching settles what is unknown (a cancelled fetch, a push that had sent everything).</param>
public sealed record Interruption(string Message, string? Details = null, bool SuggestsFetch = false);
