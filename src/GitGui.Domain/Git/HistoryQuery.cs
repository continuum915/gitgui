namespace GitGui.Domain.Git;

/// <summary>Which commits History lists: those reachable from HEAD, or from every branch, remote branch and tag.</summary>
public enum HistoryBranches
{
    Current,
    All
}

/// <summary>
/// What History's filter asks for. Every part that is set must match. The empty query lists HEAD's history as History
/// always has. Branches alone is not a filter: the graph stays correct for it.
/// </summary>
public sealed record HistoryQuery
{
    public static HistoryQuery Empty { get; } = new();

    /// <summary>Words the commit message must contain, ignoring case.</summary>
    public string? Text { get; init; }

    /// <summary>Part of the author's name or email, ignoring case.</summary>
    public string? Author { get; init; }

    public string? Path { get; init; }

    /// <summary>The first day listed, from its start (local time).</summary>
    public DateOnly? Since { get; init; }

    /// <summary>The last day listed, to its end (local time).</summary>
    public DateOnly? Until { get; init; }

    public HistoryBranches Branches { get; init; }

    /// <summary>True when anything except <see cref="Branches"/> narrows the list.</summary>
    public bool Filters =>
        !string.IsNullOrWhiteSpace(Text) || Author is not null || Path is not null || Since is not null || Until is not null;
}
