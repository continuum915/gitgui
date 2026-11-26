namespace GitGui.Domain.Git;

/// <summary>
/// Reads conflict text into a <see cref="ConflictDocument"/>.
/// <see cref="Parse"/> reads the app's own <c>git merge-file --diff3 --marker-size=32</c> output, whose markers and labels
/// cannot collide with file content. <see cref="ParseMarkers"/> reads whatever markers a working file holds (any conflict
/// style, any label, any marker size from 7 up), for <see cref="Match"/>.
/// </summary>
public static class ConflictText
{
    /// <summary>The marker size the app asks <c>merge-file</c> for.</summary>
    public const int MarkerSize = 32;

    public const string OursLabel = "CURRENT";
    public const string BaseLabel = "BASE";
    public const string TheirsLabel = "INCOMING";

    private const int MinimumMarker = 7;

    private enum Part { Outside, Ours, Base, Theirs }

    /// <summary>Splits text into lines without endings ("\r\n" or "\n"); a final line ending does not add an empty line.</summary>
    public static IReadOnlyList<string> Lines(string text, out bool endsWithNewline)
    {
        endsWithNewline = text.EndsWith('\n');
        if (text.Length == 0)
        {
            return [];
        }

        var lines = (endsWithNewline ? text[..^1] : text).Split('\n');
        return lines.Select(line => line.EndsWith('\r') ? line[..^1] : line).ToArray();
    }

    /// <summary>Reads the app's own merge-file output. Lines that are not exactly its markers are content.</summary>
    public static ConflictDocument Parse(string text) =>
        Read(text, line => line == Marker('<', MarkerSize) + " " + OursLabel ? MarkerSize : 0,
            (line, _) => line == Marker('|', MarkerSize) + " " + BaseLabel,
            (line, _) => line == Marker('=', MarkerSize),
            (line, _) => line == Marker('>', MarkerSize) + " " + TheirsLabel)
        ?? throw new FormatException("The conflict text ended inside a conflict region.");

    /// <summary>Reads a working file's markers of any style; null when a region is not closed.</summary>
    public static ConflictDocument? ParseMarkers(string text) =>
        Read(text, OpeningSize,
            (line, size) => IsLabelled(line, '|', size),
            (line, size) => line == Marker('=', size),
            (line, size) => IsLabelled(line, '>', size));

    /// <summary>
    /// Whether <paramref name="workingText"/> still holds the conflict in <paramref name="editor"/>: taking every region's
    /// current side gives the same lines in both, and so does taking every incoming side. A different conflict style
    /// (coarser regions, zdiff3's moved common lines) still matches; a hand edit anywhere does not.
    /// </summary>
    public static ConflictMatch Match(string workingText, ConflictDocument editor)
    {
        var working = ParseMarkers(workingText);
        if (working is null)
        {
            return ConflictMatch.Edited;
        }

        if (working.RegionCount == 0)
        {
            return ConflictMatch.NoMarkers;
        }

        return Side(working, RegionChoice.Current).SequenceEqual(Side(editor, RegionChoice.Current))
               && Side(working, RegionChoice.Incoming).SequenceEqual(Side(editor, RegionChoice.Incoming))
            ? ConflictMatch.Matches
            : ConflictMatch.Edited;
    }

    /// <summary>The whole file with every region resolved to <paramref name="choice"/>.</summary>
    public static IEnumerable<string> Side(ConflictDocument document, RegionChoice choice) =>
        document.Chunks.SelectMany(chunk => chunk switch
        {
            ContextChunk context => context.Lines,
            ConflictRegion region => region.Lines(choice),
            _ => []
        });

    internal static string Marker(char marker, int size) => new(marker, size);

    private static ConflictDocument? Read(
        string text, Func<string, int> opening, Func<string, int, bool> isBase, Func<string, int, bool> isSeparator, Func<string, int, bool> isClosing)
    {
        var builder = new Builder();
        foreach (var line in Lines(text, out _))
        {
            builder.Add(line, opening, isBase, isSeparator, isClosing);
        }

        return builder.Finish(text.EndsWith('\n'));
    }

    private static int OpeningSize(string line)
    {
        var size = line.TakeWhile(c => c == '<').Count();
        return size >= MinimumMarker && (line.Length == size || line[size] == ' ') ? size : 0;
    }

    private static bool IsLabelled(string line, char marker, int size) =>
        line.Length >= size && line.AsSpan(0, size).IndexOfAnyExcept(marker) < 0 && (line.Length == size || line[size] == ' ');

    private sealed class Builder
    {
        private readonly List<ConflictChunk> _chunks = [];
        private readonly List<string> _context = [];
        private readonly List<string> _ours = [];
        private readonly List<string> _base = [];
        private readonly List<string> _theirs = [];
        private Part _part = Part.Outside;
        private int _size;

        public void Add(string line, Func<string, int> opening, Func<string, int, bool> isBase, Func<string, int, bool> isSeparator, Func<string, int, bool> isClosing)
        {
            switch (_part)
            {
                case Part.Outside when opening(line) is > 0 and var size:
                    _size = size;
                    _part = Part.Ours;
                    break;
                case Part.Outside:
                    _context.Add(line);
                    break;
                case Part.Ours when isBase(line, _size):
                    _part = Part.Base;
                    break;
                case Part.Ours or Part.Base when isSeparator(line, _size):
                    _part = Part.Theirs;
                    break;
                case Part.Theirs when isClosing(line, _size):
                    Close();
                    break;
                default:
                    (_part switch { Part.Ours => _ours, Part.Base => _base, _ => _theirs }).Add(line);
                    break;
            }
        }

        public ConflictDocument? Finish(bool endsWithNewline)
        {
            if (_part != Part.Outside)
            {
                return null;
            }

            FlushContext();
            return new ConflictDocument(_chunks.ToArray(), endsWithNewline);
        }

        private void Close()
        {
            FlushContext();
            _chunks.Add(new ConflictRegion(_chunks.Count(chunk => chunk is ConflictRegion) + 1, _ours.ToArray(), _base.ToArray(), _theirs.ToArray()));
            _ours.Clear();
            _base.Clear();
            _theirs.Clear();
            _part = Part.Outside;
        }

        private void FlushContext()
        {
            if (_context.Count > 0)
            {
                _chunks.Add(new ContextChunk(_context.ToArray()));
                _context.Clear();
            }
        }
    }
}
