using System.Text.RegularExpressions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>What the filter box text asks for, or why it can't be searched.</summary>
public sealed record HistoryFilterParse(HistoryQuery Query, string? Problem = null);

/// <summary>
/// Turns History's filter box text into a query: <c>author:</c>, <c>path:</c>, <c>since:</c> and <c>until:</c> prefixes (a value with spaces
/// in quotes) and the remaining words, searched for in commit messages. An unknown prefix is just text.
/// </summary>
public static partial class HistoryFilterText
{
    /// <summary>The filter box's tooltip.</summary>
    public const string Usage = "Words: commits whose message contains them, in any case.\n"
        + "author:sam   author:\"Sam Lee\"   part of the author's name or email\n"
        + "path:src/Api   path:README.md   commits that touched it (a file is followed across renames)\n"
        + "since:monday   until:2026-11-30   since:\"3 days ago\"\n"
        + "All parts must match.";

    public static HistoryFilterParse Parse(string text, DateOnly today)
    {
        var query = HistoryQuery.Empty;
        var words = new List<string>();
        foreach (Match token in Token().Matches(text))
        {
            var (key, value) = (token.Groups["key"].Value.ToLowerInvariant(), token.Groups["value"].Value);
            if (key is "since" or "until" && !HistoryDate.TryParse(value, today, out _))
            {
                return new HistoryFilterParse(query, $"{key}: doesn't understand \"{value}\". Try {HistoryDate.Forms}.");
            }

            query = key switch
            {
                "author" when value.Length > 0 => query with { Author = value },
                "path" when value.Length > 0 => query with { Path = value },
                "since" => query with { Since = Date(value, today) },
                "until" => query with { Until = Date(value, today) },
                _ => Words(query, words, token.Value)
            };
        }

        return new HistoryFilterParse(words.Count == 0 ? query : query with { Text = string.Join(' ', words) });
    }

    /// <summary>
    /// Takes the finished prefixes out of <paramref name="text"/> as chips: a prefix is finished once a space follows it, and a
    /// date must be understood. What is left (with the caret's trailing space) stays in the box.
    /// </summary>
    public static (IReadOnlyList<HistoryFilterChip> Chips, string Remaining) TakeChips(string text, DateOnly today)
    {
        var chips = new List<HistoryFilterChip>();
        var rest = Finished().Replace(text, match =>
        {
            var (key, value) = (match.Groups["key"].Value.ToLowerInvariant(), match.Groups["value"].Value);
            if (value.Length == 0 || (key is "since" or "until" && !HistoryDate.TryParse(value, today, out _)))
            {
                return match.Value;
            }

            chips.Add(new HistoryFilterChip(key, value));
            return string.Empty;
        });
        return (chips, chips.Count == 0 ? text : rest.TrimStart());
    }

    private static DateOnly Date(string value, DateOnly today) => HistoryDate.TryParse(value, today, out var date) ? date : today;

    private static HistoryQuery Words(HistoryQuery query, List<string> words, string token)
    {
        words.Add(token.Length > 1 && token[0] == '"' && token[^1] == '"' ? token[1..^1] : token);
        return query;
    }

    /// <summary>True when the text is one short or full commit id (4 to 40 hex characters).</summary>
    public static bool IsCommitId(string text) => CommitId().IsMatch(text.Trim());

    [GeneratedRegex("^[0-9a-fA-F]{4,40}$")]
    private static partial Regex CommitId();

    // A prefix at the start or after a space, with the space that finishes it.
    [GeneratedRegex("""(?<=^|\s)(?<key>author|path|since|until):(?:"(?<value>[^"]*)"|(?<value>[^\s"]+))\s""", RegexOptions.IgnoreCase)]
    private static partial Regex Finished();

    // author:"Sam Lee" | since:monday | "quoted words" | word
    [GeneratedRegex("""(?<key>author|path|since|until):(?:"(?<value>[^"]*)"|(?<value>\S+))|"[^"]*"|\S+""", RegexOptions.IgnoreCase)]
    private static partial Regex Token();
}
