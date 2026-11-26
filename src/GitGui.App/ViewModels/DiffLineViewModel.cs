using System.Globalization;
using GitGui.App.Syntax;

namespace GitGui.App.ViewModels;

public enum DiffLineKind
{
    Context,
    Added,
    Removed,

    /// <summary>"\ No newline at end of file" and similar notes inside a hunk.</summary>
    Note
}

/// <summary>A hunk header row: the "@@ -a,b +c,d @@" range and the enclosing context Git prints after it.</summary>
public sealed record DiffHunkRow(string Range, string Context)
{
    /// <summary>The first old-side line number, used to tell identical hunks apart when staging.</summary>
    public int OldStart { get; init; }

    /// <summary>The hunk's lines as Git printed them (sign included, no line ending), to find it again when staging.</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>How many of its lines are ticked for staging.</summary>
    public HunkPicks Picks { get; init; } = new();
}

/// <summary>One diff line: its old and new line numbers (null where the side has none) and the code without its sign.</summary>
public sealed record DiffLineViewModel(DiffLineKind Kind, string Text, int? OldNumber = null, int? NewNumber = null)
{
    /// <summary>Syntax colouring for <see cref="Text"/>; empty for plain files and notes.</summary>
    public IReadOnlyList<SyntaxSpan> Spans { get; init; } = Array.Empty<SyntaxSpan>();

    /// <summary>The hunk this line belongs to, and its index in that hunk's lines.</summary>
    public DiffHunkRow? Hunk { get; init; }

    public int Index { get; init; }

    /// <summary>The tick box state of a + or - line inside a hunk; null for context lines and notes.</summary>
    public LineMark? Mark { get; init; }

    public bool CanPick => Mark is not null;

    /// <summary>Two lines are equal when they show the same thing; which hunk they belong to and their tick box do not count.</summary>
    public bool Equals(DiffLineViewModel? other) =>
        other is not null && (Kind, Text, OldNumber, NewNumber, Spans) == (other.Kind, other.Text, other.OldNumber, other.NewNumber, other.Spans);

    public override int GetHashCode() => HashCode.Combine(Kind, Text, OldNumber, NewNumber);

    /// <summary>"Tick line 42" (the new side's number for an added line, the old side's for a removed one).</summary>
    public string PickName => $"Tick line {Format(IsAdded ? NewNumber : OldNumber)}";

    public bool IsAdded => Kind == DiffLineKind.Added;

    public bool IsRemoved => Kind == DiffLineKind.Removed;

    public bool IsNote => Kind == DiffLineKind.Note;

    public string Sign => Kind switch
    {
        DiffLineKind.Added => "+",
        DiffLineKind.Removed => "-",
        _ => string.Empty
    };

    public string OldText => Format(OldNumber);

    public string NewText => Format(NewNumber);

    internal static string Format(int? number) => number?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
}

/// <summary>
/// A split-view row: the old side on the left, the new side on the right. A null side is drawn as hatched filler.
/// Context lines appear on both sides; a run of removals and the additions after it are paired row by row.
/// </summary>
public sealed record DiffSplitRow(DiffLineViewModel? Left, DiffLineViewModel? Right)
{
    public bool HasLeft => Left is not null;

    public bool HasRight => Right is not null;

    public bool IsLeftRemoved => Left?.IsRemoved == true;

    public bool IsRightAdded => Right?.IsAdded == true;

    public string LeftNumber => DiffLineViewModel.Format(Left?.OldNumber);

    public string RightNumber => DiffLineViewModel.Format(Right?.NewNumber);

    public string LeftSign => Left?.Sign ?? string.Empty;

    public string RightSign => Right?.Sign ?? string.Empty;

    public string LeftText => Left?.Text ?? string.Empty;

    public string RightText => Right?.Text ?? string.Empty;

    public IReadOnlyList<SyntaxSpan> LeftSpans => Left?.Spans ?? Array.Empty<SyntaxSpan>();

    public IReadOnlyList<SyntaxSpan> RightSpans => Right?.Spans ?? Array.Empty<SyntaxSpan>();
}

/// <summary>A parsed diff: unified rows (hunk headers and lines), counts, and whether it was cut short.</summary>
public sealed record DiffDocument(IReadOnlyList<object> Unified, int Added, int Removed, bool Truncated)
{
    public static DiffDocument Empty { get; } = new([], 0, 0, false);

    public IReadOnlyList<DiffLineViewModel> Lines => Unified.OfType<DiffLineViewModel>().ToArray();

    public bool HasRows => Unified.Count > 0;
}

/// <summary>Parses unified-diff text for display. Display-only; never alters the diff text.</summary>
public static class DiffLines
{
    public const int MaxLines = 20_000;

    /// <summary>Colouring is skipped for diffs over this many characters; they are shown plain.</summary>
    public const int MaxColouredLength = 4_000_000;

    private static readonly string[] HeaderPrefixes =
        ["diff ", "index ", "--- ", "+++ ", "new file", "deleted file", "old mode", "new mode", "similarity ", "rename ", "copy ", "Binary files "];

    /// <summary>
    /// File headers ("diff --git", "index", "---", "+++", ...) are dropped: the diff header shows the file. Inside a
    /// hunk only the first character matters, so a removed "-- note" line is never mistaken for a "--- " header.
    /// </summary>
    public static DiffDocument Parse(string text, SyntaxLanguage language = SyntaxLanguage.Plain)
    {
        var lines = text.Split('\n');
        var parser = new Parser(text.Length > MaxColouredLength ? SyntaxLanguage.Plain : language);
        foreach (var raw in lines.Take(MaxLines))
        {
            parser.Read(raw.TrimEnd('\r'));
        }

        return new DiffDocument(parser.Rows, parser.Added, parser.Removed, lines.Length > MaxLines);
    }

    private sealed class Parser(SyntaxLanguage language)
    {
        // Open comments and strings are carried per side: the old side reads context and removed lines, the new side
        // context and added lines. Both restart at each hunk, since the lines between hunks are not in the diff.
        private SyntaxCarry _oldCarry;
        private SyntaxCarry _newCarry;
        private int _oldNumber;
        private int _newNumber;
        private int _oldLeft;
        private int _newLeft;
        private bool _inHunk;
        private bool _numbered;
        private List<string>? _hunkLines;
        private DiffHunkRow? _hunk;

        public List<object> Rows { get; } = new();

        public int Added { get; private set; }

        public int Removed { get; private set; }

        public void Read(string line)
        {
            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                _hunkLines = new List<string>();
                _hunk = ParseHunk(line, out var old, out var added) with { OldStart = old.Start, Lines = _hunkLines };
                Rows.Add(_hunk);
                (_oldNumber, _oldLeft, _newNumber, _newLeft) = (old.Start, old.Count, added.Start, added.Count);
                _inHunk = _numbered = true;
                _oldCarry = _newCarry = SyntaxCarry.None;
            }
            else if (IsFileHeader(line))
            {
                _inHunk = false;
                (_hunkLines, _hunk) = (null, null);
            }
            else if (line.StartsWith("\\ ", StringComparison.Ordinal))
            {
                _hunkLines?.Add(line);
                Rows.Add(new DiffLineViewModel(DiffLineKind.Note, line[2..]));
            }
            else if (line.Length > 0 || ExpectsMoreLines)
            {
                // An empty string is the diff's trailing newline, unless the hunk still expects lines: then it is an empty
                // context line whose leading space was lost (Git writes it as a single space).
                ReadLine(line);
            }
        }

        private bool ExpectsMoreLines => _inHunk && (_oldLeft > 0 || _newLeft > 0);

        private bool IsFileHeader(string line) =>
            line.StartsWith("diff ", StringComparison.Ordinal)
            || (!_inHunk && HeaderPrefixes.Any(prefix => line.StartsWith(prefix, StringComparison.Ordinal)));

        private void ReadLine(string line)
        {
            var kind = line.FirstOrDefault() switch
            {
                '+' => DiffLineKind.Added,
                '-' => DiffLineKind.Removed,
                _ => DiffLineKind.Context
            };
            var oldNo = Count(kind != DiffLineKind.Added, ref _oldNumber, ref _oldLeft);
            var newNo = Count(kind != DiffLineKind.Removed, ref _newNumber, ref _newLeft);
            Added += kind == DiffLineKind.Added ? 1 : 0;
            Removed += kind == DiffLineKind.Removed ? 1 : 0;
            var code = line.Length > 0 ? line[1..] : string.Empty;
            Rows.Add(new DiffLineViewModel(kind, code, oldNo, newNo)
            {
                Spans = Colour(kind, code),
                Hunk = _hunk,
                Index = _hunkLines?.Count ?? 0,
                Mark = _hunk is not null && kind != DiffLineKind.Context ? new LineMark() : null
            });
            _hunkLines?.Add(line);
        }

        private IReadOnlyList<SyntaxSpan> Colour(DiffLineKind kind, string code)
        {
            if (kind == DiffLineKind.Removed)
            {
                return SyntaxHighlighter.Tokenize(language, code, ref _oldCarry);
            }

            var spans = SyntaxHighlighter.Tokenize(language, code, ref _newCarry);
            _oldCarry = kind == DiffLineKind.Context ? _newCarry : _oldCarry;
            return spans;
        }

        // The line number on one side, or null when the line is not on that side (or no hunk header numbered it).
        private int? Count(bool onSide, ref int number, ref int left)
        {
            if (!onSide || !_numbered)
            {
                return null;
            }

            left--;
            return number++;
        }
    }

    /// <summary>Pairs unified rows into split rows. Hunk headers and notes pass through unchanged.</summary>
    public static IReadOnlyList<object> Split(IReadOnlyList<object> unified)
    {
        var splitter = new Splitter(unified.Count);
        foreach (var row in unified)
        {
            splitter.Add(row);
        }

        splitter.Flush();
        return splitter.Rows;
    }

    private sealed class Splitter(int capacity)
    {
        private readonly List<DiffLineViewModel> _removals = new();
        private readonly List<DiffLineViewModel> _additions = new();

        public List<object> Rows { get; } = new(capacity);

        public void Add(object row)
        {
            switch (row)
            {
                case DiffLineViewModel { IsRemoved: true } line:
                    // A removal after additions starts a new run.
                    if (_additions.Count > 0)
                    {
                        Flush();
                    }

                    _removals.Add(line);
                    break;
                case DiffLineViewModel { IsAdded: true } line:
                    _additions.Add(line);
                    break;
                case DiffLineViewModel { Kind: DiffLineKind.Context } line:
                    Flush();
                    Rows.Add(new DiffSplitRow(line, line));
                    break;
                default:
                    Flush();
                    Rows.Add(row);
                    break;
            }
        }

        public void Flush()
        {
            for (var i = 0; i < Math.Max(_removals.Count, _additions.Count); i++)
            {
                Rows.Add(new DiffSplitRow(_removals.ElementAtOrDefault(i), _additions.ElementAtOrDefault(i)));
            }

            _removals.Clear();
            _additions.Clear();
        }
    }

    // "@@ -38,9 +38,17 @@ public sealed class AccountService" → range, context, and the first line numbers.
    private static DiffHunkRow ParseHunk(string line, out (int Start, int Count) old, out (int Start, int Count) added)
    {
        var end = line.IndexOf("@@", 2, StringComparison.Ordinal);
        var range = end < 0 ? line : line[..(end + 2)];
        var context = end < 0 ? string.Empty : line[(end + 2)..].Trim();
        var parts = range.Trim('@', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        old = Span(parts, '-');
        added = Span(parts, '+');
        return new DiffHunkRow(range, context);
    }

    // "-38,9" → (38, 9); a missing count means one line.
    private static (int Start, int Count) Span(string[] parts, char sign)
    {
        var numbers = parts.FirstOrDefault(p => p.StartsWith(sign))?[1..].Split(',') ?? [];
        return (Number(numbers.ElementAtOrDefault(0), 0), Number(numbers.ElementAtOrDefault(1), 1));
    }

    private static int Number(string? text, int fallback) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : fallback;
}
