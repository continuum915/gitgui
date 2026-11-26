namespace GitGui.Infrastructure.Git;

/// <summary>Finds lines that look like conflict markers Git wrote and nobody removed.</summary>
public static class ConflictMarkers
{
    /// <summary>Larger files are not scanned (a generated or binary file); marking them resolved is not questioned.</summary>
    public const long MaxBytes = 8 * 1024 * 1024;

    /// <summary>
    /// 1-based line numbers of <c>&lt;&lt;&lt;&lt;&lt;&lt;&lt; x</c>, <c>||||||| x</c>, <c>&gt;&gt;&gt;&gt;&gt;&gt;&gt; x</c> and a bare
    /// <c>=======</c> line. A longer run of '=' (a Markdown underline) is not a marker.
    /// </summary>
    public static IReadOnlyList<int> Find(IReadOnlyList<string> lines)
    {
        var found = new List<int>();
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index].TrimEnd('\r');
            if (line == "=======" || IsLabelled(line, '<') || IsLabelled(line, '>') || IsLabelled(line, '|'))
            {
                found.Add(index + 1);
            }
        }

        return found;
    }

    private static bool IsLabelled(string line, char marker) =>
        line.Length >= 7 && line.AsSpan(0, 7).IndexOfAnyExcept(marker) < 0 && (line.Length == 7 || line[7] == ' ');
}
