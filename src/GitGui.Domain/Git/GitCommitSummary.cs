namespace GitGui.Domain.Git;

/// <summary>One line of history. A root commit has no parents; a merge has more than one.</summary>
public sealed record GitCommitSummary(
    string Id,
    string Subject,
    string AuthorName,
    DateTimeOffset AuthorDate,
    IReadOnlyList<string> ParentIds)
{
    public string ShortId => Id.Length <= 8 ? Id : Id[..8];

    public bool IsMerge => ParentIds.Count > 1;

    public bool IsRoot => ParentIds.Count == 0;

    /// <summary>Branches and tags at this commit, as Git decorates it (empty when none, or not read).</summary>
    public IReadOnlyList<GitCommitRef> Refs { get; init; } = [];
}

public sealed record GitCommitDetails(GitCommitSummary Summary, string Body, IReadOnlyList<GitCommitFile> Files);
