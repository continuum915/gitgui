namespace GitGui.Domain.Git;

/// <summary>
/// Reads back a file the editor saved with some regions still open: the
/// editor's context lines must all be there in order, each open region must still be a marker block with the same sides,
/// and the lines between two context runs are that region's saved result. Anything else is a hand edit.
/// </summary>
public static class ConflictRecovery
{
    /// <summary>One result per region (null = still open), or null when the working file is not the editor's conflict with saved results.</summary>
    public static IReadOnlyList<string?>? Recover(string workingText, ConflictDocument editor)
    {
        if (ConflictText.ParseMarkers(workingText) is not { } working)
        {
            return null;
        }

        var tokens = working.Chunks.SelectMany(chunk => chunk is ContextChunk context ? context.Lines.Cast<object>() : [chunk]).ToArray();
        var results = new List<string?>();
        var position = 0;
        for (var i = 0; i < editor.Chunks.Count; i++)
        {
            var next = i + 1 < editor.Chunks.Count ? editor.Chunks[i + 1] as ContextChunk : null;
            position = editor.Chunks[i] switch
            {
                ContextChunk context => LinesAt(tokens, position, context.Lines) ? position + context.Lines.Count : -1,
                ConflictRegion region => Region(tokens, position, region, next, results),
                _ => -1
            };
            if (position < 0)
            {
                return null;
            }
        }

        return position == tokens.Length ? results : null;
    }

    // An open region is the same marker block; a settled one is the plain lines up to the next context run.
    private static int Region(object[] tokens, int position, ConflictRegion region, ContextChunk? next, List<string?> results)
    {
        if (position < tokens.Length && tokens[position] is ConflictRegion open && open.Ours.SequenceEqual(region.Ours) && open.Theirs.SequenceEqual(region.Theirs))
        {
            results.Add(null);
            return position + 1;
        }

        var end = next is null ? tokens.Length : Find(tokens, position, next.Lines);
        if (end < 0 || tokens[position..end].Any(token => token is not string))
        {
            return -1;
        }

        results.Add(string.Join('\n', tokens[position..end].Cast<string>()));
        return end;
    }

    private static int Find(object[] tokens, int from, IReadOnlyList<string> lines)
    {
        for (var start = from; start + lines.Count <= tokens.Length; start++)
        {
            if (LinesAt(tokens, start, lines))
            {
                return start;
            }
        }

        return -1;
    }

    private static bool LinesAt(object[] tokens, int position, IReadOnlyList<string> lines) =>
        position + lines.Count <= tokens.Length && lines.Select((line, i) => tokens[position + i] is string text && text == line).All(same => same);
}
