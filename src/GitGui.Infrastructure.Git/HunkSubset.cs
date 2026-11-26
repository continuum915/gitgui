using System.Globalization;
using System.Text;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// One hunk cut down to the selected + and - lines, as bytes with a recounted "@@" header.
/// Applied forward (stage), the patch's old side must match the index: an unselected - line stays as context and an
/// unselected + line is left out. Applied in reverse (unstage, discard) the new side must match instead, so the roles swap:
/// an unselected + line stays as context and an unselected - line is left out.
/// </summary>
public static class HunkSubset
{
    private enum Fate
    {
        Keep,
        Context,
        Drop,
        Note
    }

    /// <summary>The "@@" line and body for <paramref name="selected"/> lines of <paramref name="hunk"/>, or null when none of them is a + or - line.</summary>
    public static byte[]? Build(byte[] diff, HunkPatch.Hunk hunk, IReadOnlyCollection<int> selected, bool reverse)
    {
        if (!selected.Any(index => index < hunk.Lines.Count && hunk.Lines[index] is ['+' or '-', ..]))
        {
            return null;
        }

        var body = new MemoryStream();
        var (old, @new) = (0, 0);
        var previous = Fate.Keep;
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            var sign = hunk.Lines[i].Length > 0 ? hunk.Lines[i][0] : ' ';
            var fate = FateOf(sign, selected.Contains(i), reverse, previous);
            previous = fate == Fate.Note ? previous : fate;
            var (oldStep, newStep) = Write(body, diff, hunk.Ranges[i + 1], sign, fate);
            (old, @new) = (old + oldStep, @new + newStep);
        }

        return [.. Header(diff, hunk.Ranges[0], old, @new), .. body.ToArray()];
    }

    // A picked line, or a context line, is kept. An unpicked line stays as context when its side must still match, else it
    // goes. "\ No newline at end of file" belongs to the line before it, so it goes where that line went.
    private static Fate FateOf(char sign, bool picked, bool reverse, Fate previous) => sign switch
    {
        '\\' => previous == Fate.Drop ? Fate.Drop : Fate.Note,
        '+' or '-' when picked => Fate.Keep,
        '+' => reverse ? Fate.Context : Fate.Drop,
        '-' => reverse ? Fate.Drop : Fate.Context,
        _ => Fate.Keep
    };

    // Writes the line as its fate says and returns how many lines it adds to the old and new sides.
    private static (int Old, int New) Write(MemoryStream body, byte[] diff, (int Start, int Length) line, char sign, Fate fate)
    {
        if (fate == Fate.Drop)
        {
            return (0, 0);
        }

        body.WriteByte(fate == Fate.Context ? (byte)' ' : diff[line.Start]);
        body.Write(diff, line.Start + 1, line.Length - 1);
        return fate switch
        {
            Fate.Note => (0, 0),
            Fate.Context => (1, 1),
            _ => (sign == '+' ? 0 : 1, sign == '-' ? 0 : 1)
        };
    }

    // "@@ -a,b +c,d @@ context" with b and d replaced; the context after the second "@@" is copied as bytes.
    private static byte[] Header(byte[] diff, (int Start, int Length) line, int old, int @new)
    {
        var text = Encoding.ASCII.GetString(diff, line.Start, Math.Min(line.Length, 64));
        var close = text.IndexOf("@@", 2, StringComparison.Ordinal);
        var parts = text[2..close].Trim().Split(' ');
        var range = string.Create(CultureInfo.InvariantCulture, $"@@ -{Start(parts[0])},{old} +{Start(parts[1])},{@new} @@");
        return [.. Encoding.ASCII.GetBytes(range), .. diff.AsSpan(line.Start + close + 2, line.Length - close - 2)];
    }

    private static string Start(string side) => side[1..].Split(',')[0];
}
