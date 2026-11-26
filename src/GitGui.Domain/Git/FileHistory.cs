namespace GitGui.Domain.Git;

/// <summary>
/// One commit in a file's history, with the file as that commit changed it: its path there, the path it was renamed or
/// copied from, and its state against the commit's first parent.
/// </summary>
public sealed record FileRevision(GitCommitSummary Commit, GitCommitFile File);

/// <summary>
/// Where a file's history starts: HEAD with the working file (<see cref="Head"/>), or a fixed commit. A commit id is
/// hexadecimal only, so it can never be read by Git as an option or a revision expression.
/// </summary>
public sealed record FileHistoryStart
{
    private FileHistoryStart(string? commitId) => CommitId = commitId;

    /// <summary>HEAD, with the working file on top (the Uncommitted row and the working file's blame).</summary>
    public static FileHistoryStart Head { get; } = new((string?)null);

    /// <summary>The commit the list starts at, or null for <see cref="Head"/>.</summary>
    public string? CommitId { get; }

    public bool IsHead => CommitId is null;

    /// <summary>What Git is given as the start: the commit id, or <c>HEAD</c>.</summary>
    public string Revision => CommitId ?? "HEAD";

    /// <summary>A start at <paramref name="commitId"/>; throws unless it is a 7–64 digit hexadecimal id.</summary>
    public static FileHistoryStart At(string commitId) =>
        IsCommitId(commitId) ? new FileHistoryStart(commitId) : throw new ArgumentException("That is not a commit id.", nameof(commitId));

    public static bool IsCommitId(string? text) =>
        text is { Length: >= 7 and <= 64 } && text.All(char.IsAsciiHexDigit);
}

/// <summary>The newest commits that changed a file, and whether Git listed more than were asked for.</summary>
public sealed record FileHistoryPage(IReadOnlyList<FileRevision> Revisions, bool HasMore)
{
    public static FileHistoryPage Empty { get; } = new([], false);
}
