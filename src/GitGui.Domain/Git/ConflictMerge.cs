using System.Text;
using System.Text.Unicode;

namespace GitGui.Domain.Git;

/// <summary>
/// Builds the text written for a conflicted file: the context plus each
/// region's result, in the working file's line ending. A result is the region's text as shown in its result box
/// (lines joined by "\n"; an empty string is no lines); null leaves the region open.
/// </summary>
public static class ConflictMerge
{
    /// <summary>The text for Mark resolved. Every region must have a result.</summary>
    public static string Build(ConflictDocument document, IReadOnlyList<string?> results, string lineEnding)
    {
        if (results.Count != document.RegionCount || results.Any(result => result is null))
        {
            throw new ArgumentException("Every conflict region needs a result before the file can be resolved.", nameof(results));
        }

        return Write(document, results, null, lineEnding);
    }

    /// <summary>The text for Save: settled regions resolved, open ones written back as standard 7-character markers with the base.</summary>
    public static string BuildPartial(ConflictDocument document, IReadOnlyList<string?> results, ConflictMarkerLabels labels, string lineEnding)
    {
        if (results.Count != document.RegionCount)
        {
            throw new ArgumentException("There must be one result (or null) per conflict region.", nameof(results));
        }

        return Write(document, results, labels, lineEnding);
    }

    /// <summary>A region's text for its result box: its lines joined by "\n".</summary>
    public static string Text(IReadOnlyList<string> lines) => string.Join('\n', lines);

    /// <summary>"\r\n" when most line breaks in <paramref name="text"/> are CRLF, otherwise "\n".</summary>
    public static string DominantLineEnding(string text)
    {
        var breaks = text.Count(c => c == '\n');
        var crlf = 0;
        for (var i = text.IndexOf("\r\n", StringComparison.Ordinal); i >= 0; i = text.IndexOf("\r\n", i + 2, StringComparison.Ordinal))
        {
            crlf++;
        }

        return crlf > 0 && crlf * 2 >= breaks ? "\r\n" : "\n";
    }

    private static string Write(ConflictDocument document, IReadOnlyList<string?> results, ConflictMarkerLabels? labels, string lineEnding)
    {
        var lines = new List<string>();
        foreach (var chunk in document.Chunks)
        {
            switch (chunk)
            {
                case ContextChunk context:
                    lines.AddRange(context.Lines);
                    break;
                case ConflictRegion region when results[region.Index - 1] is { } result:
                    lines.AddRange(ResultLines(result));
                    break;
                case ConflictRegion region:
                    lines.AddRange(Markers(region, labels!));
                    break;
            }
        }

        var text = new StringBuilder(string.Join(lineEnding, lines));
        if (document.EndsWithNewline && lines.Count > 0)
        {
            text.Append(lineEnding);
        }

        return text.ToString();
    }

    private static IEnumerable<string> ResultLines(string result) =>
        result.Length == 0 ? [] : result.Split('\n').Select(line => line.EndsWith('\r') ? line[..^1] : line);

    private static IEnumerable<string> Markers(ConflictRegion region, ConflictMarkerLabels labels) =>
    [
        Labelled('<', labels.Ours), .. region.Ours,
        Labelled('|', labels.Base), .. region.Base,
        ConflictText.Marker('=', 7), .. region.Theirs,
        Labelled('>', labels.Theirs)
    ];

    private static string Labelled(char marker, string label) => ConflictText.Marker(marker, 7) + (label.Length > 0 ? " " + label : string.Empty);
}

/// <summary>Turns a working file's bytes into text and back, keeping its encoding and byte order mark.</summary>
public static class ConflictFileText
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static ConflictEncoding Detect(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0xEF, 0xBB, 0xBF, ..] => ConflictEncoding.Utf8Bom,
        [0xFF, 0xFE, ..] => ConflictEncoding.Utf16LeBom,
        [0xFE, 0xFF, ..] => ConflictEncoding.Utf16BeBom,
        _ when IsUtf8(bytes) => ConflictEncoding.Utf8,
        _ => ConflictEncoding.Unsupported
    };

    /// <summary>The text without its byte order mark; null when the encoding is not supported.</summary>
    public static string? Decode(byte[] bytes, ConflictEncoding encoding) => encoding switch
    {
        ConflictEncoding.Utf8 => StrictUtf8.GetString(bytes),
        ConflictEncoding.Utf8Bom => StrictUtf8.GetString(bytes, 3, bytes.Length - 3),
        ConflictEncoding.Utf16LeBom => Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2),
        ConflictEncoding.Utf16BeBom => Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2),
        _ => null
    };

    /// <summary>The bytes to write, with the same byte order mark the file had.</summary>
    public static byte[] Encode(string text, ConflictEncoding encoding) => encoding switch
    {
        ConflictEncoding.Utf8Bom => [0xEF, 0xBB, 0xBF, .. StrictUtf8.GetBytes(text)],
        ConflictEncoding.Utf16LeBom => [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)],
        ConflictEncoding.Utf16BeBom => [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(text)],
        ConflictEncoding.Utf8 => StrictUtf8.GetBytes(text),
        _ => throw new ArgumentException("This encoding can't be written.", nameof(encoding))
    };

    private static bool IsUtf8(ReadOnlySpan<byte> bytes) => Utf8.IsValid(bytes);
}
