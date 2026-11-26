using System.Text;
using System.Text.RegularExpressions;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// One file's raw <c>git diff</c> output split into its header and hunks, and cut into a single-hunk patch for
/// <c>git apply</c>. Works on bytes so CRLF, a missing final newline and non-UTF-8 text survive exactly.
/// </summary>
public sealed partial class HunkPatch
{
    private static readonly string[] UnsupportedHeaders =
        ["new file mode", "deleted file mode", "old mode", "rename from", "copy from", "similarity index", "Binary files", "GIT binary patch"];

    private readonly byte[] _diff;
    private readonly int _headerLength;

    private HunkPatch(byte[] diff, int headerLength, IReadOnlyList<Hunk> hunks, bool isSupported)
    {
        _diff = diff;
        _headerLength = headerLength;
        Hunks = hunks;
        IsSupported = isSupported;
    }

    /// <summary>A hunk: its byte range in the diff, its old-side start line and its lines (decoded, without line endings).</summary>
    public sealed record Hunk(int Start, int End, int OldStart, IReadOnlyList<string> Lines)
    {
        /// <summary>The byte range of the "@@" line, then of each line in <see cref="Lines"/>.</summary>
        public IReadOnlyList<(int Start, int Length)> Ranges { get; init; } = [];
    }

    public IReadOnlyList<Hunk> Hunks { get; }

    /// <summary>False for diffs that cannot be applied hunk by hunk: binary, added, deleted, renamed or copied files, mode changes, submodules.</summary>
    public bool IsSupported { get; }

    public static HunkPatch Parse(byte[] diff)
    {
        var lines = SplitLines(diff);
        var first = lines.FindIndex(line => Decode(diff, line).StartsWith("@@ ", StringComparison.Ordinal));
        var headerLines = (first < 0 ? lines : lines.Take(first)).Select(line => Decode(diff, line)).ToArray();
        var hunks = first < 0 ? [] : ReadHunks(diff, lines.Skip(first).ToList());
        var headerLength = first < 0 ? diff.Length : lines[first].Start;
        return new HunkPatch(diff, headerLength, hunks, IsApplicable(headerLines, hunks));
    }

    /// <summary>
    /// The patch for the hunk whose lines equal <paramref name="lines"/> ("\ No newline" markers and CRs ignored), the one
    /// nearest <paramref name="oldStart"/> if several match; null when none does. With <paramref name="selected"/> (indices
    /// into the hunk's lines) only those + and - lines are kept; see <see cref="HunkSubset"/> for the rest and for
    /// <paramref name="reverse"/>.
    /// </summary>
    public byte[]? Build(int oldStart, IReadOnlyList<string> lines, IReadOnlyCollection<int>? selected = null, bool reverse = false)
    {
        var wanted = Comparable(lines);
        var hunk = Hunks
            .Where(candidate => Comparable(candidate.Lines).SequenceEqual(wanted))
            .OrderBy(candidate => Math.Abs(candidate.OldStart - oldStart))
            .FirstOrDefault();
        if (hunk is null)
        {
            return null;
        }

        if (selected is not null)
        {
            var body = HunkSubset.Build(_diff, hunk, selected, reverse);
            return body is null ? null : [.. _diff.AsSpan(0, _headerLength), .. body];
        }

        var patch = new byte[_headerLength + hunk.End - hunk.Start];
        Array.Copy(_diff, 0, patch, 0, _headerLength);
        Array.Copy(_diff, hunk.Start, patch, _headerLength, hunk.End - hunk.Start);
        return patch;
    }

    private static bool IsApplicable(IReadOnlyList<string> header, IReadOnlyList<Hunk> hunks) =>
        hunks.Count > 0
        && header.Count(line => line.StartsWith("diff --git ", StringComparison.Ordinal)) == 1
        && !header.Any(line => UnsupportedHeaders.Any(marker => line.StartsWith(marker, StringComparison.Ordinal)))
        && !hunks.SelectMany(hunk => hunk.Lines).Any(line => line.Length > 0 && line[1..].StartsWith("Subproject commit ", StringComparison.Ordinal));

    private static List<Hunk> ReadHunks(byte[] diff, List<(int Start, int Length)> lines)
    {
        var hunks = new List<Hunk>();
        for (var i = 0; i < lines.Count;)
        {
            var header = Decode(diff, lines[i]);
            var end = i + 1;
            while (end < lines.Count && !Decode(diff, lines[end]).StartsWith("@@ ", StringComparison.Ordinal))
            {
                end++;
            }

            var body = lines.Skip(i + 1).Take(end - i - 1).Select(line => Decode(diff, line)).ToArray();
            var last = lines[end - 1];
            hunks.Add(new Hunk(lines[i].Start, last.Start + last.Length, OldStart(header), body) { Ranges = lines.Skip(i).Take(end - i).ToArray() });
            i = end;
        }

        return hunks;
    }

    private static int OldStart(string header)
    {
        var match = HunkHeader().Match(header);
        return match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
    }

    private static IEnumerable<string> Comparable(IEnumerable<string> lines) =>
        lines.Where(line => !line.StartsWith('\\')).Select(line => line.TrimEnd('\r'));

    // Each line's start and length, including its LF; a last line without LF is kept as it is.
    private static List<(int Start, int Length)> SplitLines(byte[] diff)
    {
        var lines = new List<(int, int)>();
        var start = 0;
        for (var i = 0; i < diff.Length; i++)
        {
            if (diff[i] == (byte)'\n')
            {
                lines.Add((start, i - start + 1));
                start = i + 1;
            }
        }

        if (start < diff.Length)
        {
            lines.Add((start, diff.Length - start));
        }

        return lines;
    }

    private static string Decode(byte[] diff, (int Start, int Length) line) =>
        Encoding.UTF8.GetString(diff, line.Start, line.Length).TrimEnd('\n').TrimEnd('\r');

    [GeneratedRegex(@"^@@ -(\d+)")]
    private static partial Regex HunkHeader();
}
