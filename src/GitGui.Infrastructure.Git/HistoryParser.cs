using System.Globalization;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Parses the machine formats requested from <c>git log</c> and <c>git diff-tree</c>.</summary>
internal static class HistoryParser
{
    /// <summary>Field separator inside one commit record (ASCII unit separator, never in a name or subject).</summary>
    public const char Field = '\u001f';

    /// <summary>
    /// The --format string: id, author name, author date (strict ISO), parents, decorations, subject. Use it with
    /// --decorate=full so decorations are full ref names (refs/heads/…, refs/remotes/…, tag: refs/tags/…).
    /// </summary>
    public const string SummaryFormat = "%H%x1f%an%x1f%aI%x1f%P%x1f%D%x1f%s";

    public const int SummaryFields = 6;

    public static IReadOnlyList<GitCommitSummary> ParseLog(string output) =>
        output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(record => ParseSummary(record.Trim('\n', '\r')))
            .ToArray();

    public static GitCommitSummary ParseSummary(string record)
    {
        var fields = record.Split(Field);
        if (fields.Length < SummaryFields)
        {
            throw new FormatException("Unexpected git log output.");
        }

        var parents = fields[3].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var date = DateTimeOffset.TryParse(fields[2], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : DateTimeOffset.MinValue;

        // A subject cannot contain the separator, but rejoin defensively rather than lose text.
        return new GitCommitSummary(fields[0], string.Join(Field, fields.Skip(5)), fields[1], date, parents)
        {
            Refs = ParseRefs(fields[4])
        };
    }

    /// <summary>Parses <c>--name-status -z</c>: status, then one path (two for renames and copies), NUL separated.</summary>
    public static IReadOnlyList<GitCommitFile> ParseNameStatus(string output)
    {
        var parts = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var files = new List<GitCommitFile>();
        for (var i = 0; i < parts.Length; i++)
        {
            var code = parts[i].Trim()[0];
            if (code is 'R' or 'C')
            {
                files.Add(new GitCommitFile(parts[i + 2], parts[i + 1], code == 'R' ? GitFileState.Renamed : GitFileState.Copied));
                i += 2;
            }
            else
            {
                files.Add(new GitCommitFile(parts[i + 1], null, StateOf(code)));
                i++;
            }
        }

        return files;
    }

    /// <summary>
    /// Parses a full-name decoration ("HEAD -> refs/heads/main, refs/remotes/origin/main, tag: refs/tags/v1"). A bare
    /// "HEAD" (detached), remote HEAD aliases and other refs (stash, notes) are left out.
    /// </summary>
    public static IReadOnlyList<GitCommitRef> ParseRefs(string decoration) =>
        decoration.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ParseRef)
            .OfType<GitCommitRef>()
            .ToArray();

    private static GitCommitRef? ParseRef(string entry)
    {
        const string head = "HEAD -> ";
        var isHead = entry.StartsWith(head, StringComparison.Ordinal);
        var name = isHead ? entry[head.Length..] : entry;
        return name switch
        {
            _ when name.StartsWith("refs/heads/", StringComparison.Ordinal) => new GitCommitRef(name["refs/heads/".Length..], GitRefKind.LocalBranch, isHead),
            _ when name.StartsWith("tag: refs/tags/", StringComparison.Ordinal) => new GitCommitRef(name["tag: refs/tags/".Length..], GitRefKind.Tag),
            _ when name.StartsWith("refs/remotes/", StringComparison.Ordinal) && !name.EndsWith("/HEAD", StringComparison.Ordinal) =>
                new GitCommitRef(name["refs/remotes/".Length..], GitRefKind.RemoteBranch),
            _ => null
        };
    }

    /// <summary>
    /// Parses <c>--numstat -z</c> into added/deleted counts by (new) path. Each record is "added TAB deleted TAB path"
    /// ended by NUL; a rename leaves the path empty and is followed by the old and new paths as two more NUL-ended
    /// fields. Binary files report "-" and get null counts.
    /// </summary>
    public static IReadOnlyDictionary<string, (int? Added, int? Deleted)> ParseNumStat(string output)
    {
        var parts = output.Split('\0');
        var counts = new Dictionary<string, (int? Added, int? Deleted)>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Length; i++)
        {
            var fields = parts[i].TrimStart('\n').Split('\t');
            if (fields.Length < 3)
            {
                continue;
            }

            var path = fields[2].Length > 0 ? fields[2] : parts.ElementAtOrDefault(i += 2);
            if (path is not null)
            {
                counts[path] = (Count(fields[0]), Count(fields[1]));
            }
        }

        return counts;
    }

    private static int? Count(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static GitFileState StateOf(char code) => code switch
    {
        'A' => GitFileState.Added,
        'D' => GitFileState.Deleted,
        _ => GitFileState.Modified
    };
}
