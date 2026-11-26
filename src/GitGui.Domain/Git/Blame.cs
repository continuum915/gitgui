namespace GitGui.Domain.Git;

/// <summary>One line of a blamed file: its number there (from 1), the commit that last changed it and its number in that commit.</summary>
public sealed record BlameLine(int Number, string CommitId, int OriginalNumber);

/// <summary>
/// A commit as blame reports it. <see cref="Path"/> is the file's path in that commit (blame follows renames);
/// <see cref="PreviousId"/>/<see cref="PreviousPath"/> are where the file was just before it, absent on a root or boundary.
/// </summary>
public sealed record BlameCommit(string Id, string Author, DateTimeOffset AuthorTime, string Summary, string Path)
{
    /// <summary>The commit just before this one that had the file (Git's <c>previous</c>), or null.</summary>
    public string? PreviousId { get; init; }

    /// <summary>The file's path in <see cref="PreviousId"/>, or null.</summary>
    public string? PreviousPath { get; init; }

    /// <summary>A root commit, or the boundary of the blamed range (Git's <c>boundary</c>): nothing before it to blame.</summary>
    public bool IsBoundary { get; init; }

    /// <summary>Git's id for lines that are not committed yet (the working file's own changes).</summary>
    public const string UncommittedId = "0000000000000000000000000000000000000000";

    public bool IsUncommitted => Id.Trim('0').Length == 0;

    public string ShortId => Id.Length <= 8 ? Id : Id[..8];

    /// <summary>Whether "Blame the parent" can go further back: Git named the commit and path before this one.</summary>
    public bool HasPrevious => PreviousId is not null && PreviousPath is not null;
}

public enum BlameFileKind
{
    Text,

    /// <summary>The blob has a NUL in its first 8,000 bytes (Git's own test); blame was not run.</summary>
    Binary,

    /// <summary>Over 2 MB or 20,000 lines; blame was not run (or its output was over the cap).</summary>
    TooLarge,

    /// <summary>The path is not in that revision (deleted, untracked, or not yet added).</summary>
    Missing
}

/// <summary>A blamed file: every line with its commit, the commits by id, and the file's text (lines joined by \n).</summary>
public sealed record BlameFile(
    BlameFileKind Kind,
    IReadOnlyList<BlameLine> Lines,
    IReadOnlyDictionary<string, BlameCommit> Commits,
    string Text)
{
    /// <summary>Blame stops above this many lines (the merge tool's cap).</summary>
    public const int MaxLines = 20_000;

    /// <summary>Blame stops above this many bytes (the merge tool's cap).</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>The file's line count when known (for <see cref="BlameFileKind.TooLarge"/>: null when only its size was read).</summary>
    public int? LineCount { get; init; }

    public static BlameFile Binary { get; } = Of(BlameFileKind.Binary);

    public static BlameFile Missing { get; } = Of(BlameFileKind.Missing);

    public static BlameFile TooLarge(int? lineCount) => Of(BlameFileKind.TooLarge) with { LineCount = lineCount };

    private static BlameFile Of(BlameFileKind kind) => new(kind, [], new Dictionary<string, BlameCommit>(), string.Empty);
}

/// <summary>Consecutive lines last changed by one commit: <see cref="Count"/> lines from line <see cref="Start"/>.</summary>
public sealed record BlameRun(int Start, int Count, string CommitId)
{
    public int End => Start + Count - 1;
}

/// <summary>Groups blame into runs and ranks commits by age for the gutter's stripe. Pure.</summary>
public static class BlameRuns
{
    public static IReadOnlyList<BlameRun> Of(IReadOnlyList<BlameLine> lines)
    {
        var runs = new List<BlameRun>();
        var index = 0;
        while (index < lines.Count)
        {
            var first = lines[index];
            var count = 1;
            while (index + count < lines.Count && lines[index + count].CommitId == first.CommitId)
            {
                count++;
            }

            runs.Add(new BlameRun(first.Number, count, first.CommitId));
            index += count;
        }

        return runs;
    }

    /// <summary>
    /// Each commit's place from newest (0) to oldest, by author time; uncommitted lines are newest. Ties keep the
    /// same rank. <see cref="Age"/> turns a rank into 0 (newest) … 1 (oldest).
    /// </summary>
    public static IReadOnlyDictionary<string, int> AgeRanks(IEnumerable<BlameCommit> commits)
    {
        var times = commits
            .Select(commit => (commit.Id, Time: commit.IsUncommitted ? DateTimeOffset.MaxValue : commit.AuthorTime))
            .ToArray();
        var rank = times.Select(t => t.Time).Distinct().OrderDescending()
            .Select((time, index) => (time, index))
            .ToDictionary(pair => pair.time, pair => pair.index);
        return times.ToDictionary(t => t.Id, t => rank[t.Time], StringComparer.Ordinal);
    }

    public static double Age(int rank, int ranks) => ranks <= 1 ? 0 : (double)rank / (ranks - 1);
}
