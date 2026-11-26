namespace GitGui.App.Palette;

/// <summary>A run of matched characters in a label, for bold rendering.</summary>
public readonly record struct MatchRange(int Start, int Length);

/// <summary>
/// How well a label matched a query. A higher <see cref="Score"/> is better. <see cref="Ranges"/> is empty when the
/// match came from an alias or the query was empty.
/// </summary>
public sealed record PaletteMatch(int Score, IReadOnlyList<MatchRange> Ranges)
{
    public static readonly PaletteMatch Neutral = new(0, []);
}

/// <summary>
/// The palette's ranked, case-insensitive subsequence matcher. Tiers, best first: exact, prefix, word start (a run
/// that starts a word, or every character on a word start: "ftl" for "feature/transfer-limits"), contiguous, scattered.
/// Within a tier the shorter label wins. Words start after space, '/', '-', '_' and '.'.
/// </summary>
public static class PaletteMatcher
{
    private const int TierWidth = 1000;
    private const int AliasPenalty = TierWidth / 2;
    private const int FileNameBand = 10 * TierWidth;

    private enum Tier { Scattered = 1, Contiguous, WordStart, Prefix, Exact }

    /// <summary>Matches <paramref name="label"/>; null when some query character is missing or out of order.</summary>
    public static PaletteMatch? Match(string label, string query)
    {
        var q = query.Trim();
        if (q.Length == 0)
        {
            return PaletteMatch.Neutral;
        }

        if (Locate(label, q) is not { } found)
        {
            return null;
        }

        var score = (int)found.Tier * TierWidth + (TierWidth - 1 - Math.Min(label.Length, TierWidth - 1));
        return new PaletteMatch(score, Merge(found.Positions));
    }

    /// <summary>Matches the label, or else the best alias (scored a half tier lower, with no highlight).</summary>
    public static PaletteMatch? Match(string label, IEnumerable<string> aliases, string query)
    {
        if (Match(label, query) is { } direct)
        {
            return direct;
        }

        var best = aliases.Select(alias => Match(alias, query)).OfType<PaletteMatch>().MaxBy(match => match.Score);
        return best is null ? null : new PaletteMatch(best.Score - AliasPenalty, []);
    }

    /// <summary>Matches a '/'-separated path: a match on the file name ranks above any match on the whole path.</summary>
    public static PaletteMatch? MatchPath(string path, string query)
    {
        var nameStart = path.LastIndexOf('/') + 1;
        if (nameStart > 0 && query.Trim().Length > 0 && Match(path[nameStart..], query) is { } onName)
        {
            var shifted = onName.Ranges.Select(range => range with { Start = range.Start + nameStart }).ToArray();
            return new PaletteMatch(onName.Score + FileNameBand, shifted);
        }

        return Match(path, query);
    }

    /// <summary>Keeps the matching items, best first; equal scores keep their input order.</summary>
    public static IReadOnlyList<(T Item, PaletteMatch Match)> Rank<T>(IEnumerable<T> items, Func<T, PaletteMatch?> match) =>
        items.Select(item => (Item: item, Match: match(item)))
            .Where(pair => pair.Match is not null)
            .Select(pair => (pair.Item, Match: pair.Match!))
            .OrderByDescending(pair => pair.Match.Score)
            .ToArray();

    private static (Tier Tier, int[] Positions)? Locate(string label, string q)
    {
        if (string.Equals(label, q, StringComparison.OrdinalIgnoreCase))
        {
            return (Tier.Exact, Run(0, q.Length));
        }

        var at = label.IndexOf(q, StringComparison.OrdinalIgnoreCase);
        if (at == 0)
        {
            return (Tier.Prefix, Run(0, q.Length));
        }

        if (at > 0 && WordStartRun(label, q) is { } run)
        {
            return (Tier.WordStart, Run(run, q.Length));
        }

        if (Initials(label, q) is { } initials)
        {
            return (Tier.WordStart, initials);
        }

        if (at > 0)
        {
            return (Tier.Contiguous, Run(at, q.Length));
        }

        return Subsequence(label, q) is { } scattered ? (Tier.Scattered, scattered) : null;
    }

    private static int? WordStartRun(string label, string q)
    {
        for (var at = label.IndexOf(q, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = label.IndexOf(q, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (IsWordStart(label, at))
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>Every query character on a word start, in order.</summary>
    private static int[]? Initials(string label, string q)
    {
        var positions = new List<int>(q.Length);
        for (var i = 0; i < label.Length && positions.Count < q.Length; i++)
        {
            if (IsWordStart(label, i) && SameChar(label[i], q[positions.Count]))
            {
                positions.Add(i);
            }
        }

        return positions.Count == q.Length ? positions.ToArray() : null;
    }

    private static int[]? Subsequence(string label, string q)
    {
        var positions = new int[q.Length];
        var from = 0;
        for (var i = 0; i < q.Length; i++)
        {
            var found = label.IndexOf(q[i].ToString(), from, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return null;
            }

            positions[i] = found;
            from = found + 1;
        }

        return positions;
    }

    private static bool IsWordStart(string label, int index) => index == 0 || label[index - 1] is ' ' or '/' or '-' or '_' or '.';

    private static bool SameChar(char a, char b) => char.ToUpperInvariant(a) == char.ToUpperInvariant(b);

    private static int[] Run(int start, int length) => Enumerable.Range(start, length).ToArray();

    private static MatchRange[] Merge(int[] positions)
    {
        var ranges = new List<MatchRange>();
        foreach (var position in positions)
        {
            if (ranges.Count > 0 && ranges[^1].Start + ranges[^1].Length == position)
            {
                ranges[^1] = ranges[^1] with { Length = ranges[^1].Length + 1 };
            }
            else
            {
                ranges.Add(new MatchRange(position, 1));
            }
        }

        return ranges.ToArray();
    }
}
