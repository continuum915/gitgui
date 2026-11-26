namespace GitGui.App.Syntax;

/// <summary>
/// A cursor over one line that collects coloured spans. Offsets passed to its methods are relative to the cursor.
/// <see cref="Carry"/> comes in from the previous line and goes out to the next one.
/// </summary>
internal sealed class SyntaxScanner
{
    private readonly string _line;
    private readonly List<SyntaxSpan> _spans = new();
    private int _pos;

    public SyntaxScanner(string line, SyntaxCarry carry)
    {
        _line = line;
        Carry = carry;
    }

    public SyntaxCarry Carry { get; set; }

    public IReadOnlyList<SyntaxSpan> Spans => _spans;

    public bool AtEnd => _pos >= _line.Length;

    /// <summary>The character at the cursor plus <paramref name="offset"/> (negative looks back), or '\0' outside the line.</summary>
    public char Peek(int offset = 0) => _pos + offset >= 0 && _pos + offset < _line.Length ? _line[_pos + offset] : '\0';

    /// <summary>Whether the text before the cursor, ignoring blanks, ends with the whole word <paramref name="word"/>.</summary>
    public bool AfterWord(string word)
    {
        var end = _pos;
        while (end > 0 && char.IsWhiteSpace(_line[end - 1]))
        {
            end--;
        }

        var start = end - word.Length;
        return start >= 0
            && string.CompareOrdinal(_line, start, word, 0, word.Length) == 0
            && (start == 0 || !char.IsLetterOrDigit(_line[start - 1]));
    }

    public bool StartsWith(string text, int offset = 0) =>
        _pos + offset <= _line.Length && string.CompareOrdinal(_line, _pos + offset, text, 0, text.Length) == 0;

    public string Slice(int offset, int length) => _line.Substring(_pos + offset, Math.Min(length, _line.Length - _pos - offset));

    public int CountWhile(Func<char, bool> predicate)
    {
        var count = 0;
        while (_pos + count < _line.Length && predicate(_line[_pos + count]))
        {
            count++;
        }

        return count;
    }

    /// <summary>The first non-blank character at or after <paramref name="offset"/>, or '\0'.</summary>
    public char NextNonSpace(int offset)
    {
        var index = _pos + offset;
        while (index < _line.Length && char.IsWhiteSpace(_line[index]))
        {
            index++;
        }

        return index < _line.Length ? _line[index] : '\0';
    }

    public void Skip(int length) => _pos = Math.Min(_line.Length, _pos + length);

    public void Emit(int length, SyntaxKind kind)
    {
        length = Math.Min(length, _line.Length - _pos);
        if (length > 0)
        {
            _spans.Add(new SyntaxSpan(_pos, length, kind));
        }

        _pos += length;
    }

    public void EmitToEnd(SyntaxKind kind, SyntaxCarry carry = SyntaxCarry.None)
    {
        Emit(_line.Length - _pos, kind);
        Carry = carry;
    }

    /// <summary>
    /// Colours up to and including <paramref name="end"/>, searching from <paramref name="offset"/> (default: just past
    /// the opening delimiter of the same length). Not found: colours to the end of the line and carries
    /// <paramref name="open"/>. Returns whether the construct closed on this line.
    /// </summary>
    public bool EmitUntil(string end, SyntaxKind kind, SyntaxCarry open, int? offset = null)
    {
        var from = _pos + (offset ?? end.Length);
        var found = from <= _line.Length ? _line.IndexOf(end, from, StringComparison.Ordinal) : -1;
        if (found < 0)
        {
            EmitToEnd(kind, open);
            return false;
        }

        Emit(found + end.Length - _pos, kind);
        Carry = SyntaxCarry.None;
        return true;
    }

    /// <summary>Length from the cursor through the closing quote of a backslash-escaped string, or to the line's end.</summary>
    public int FindQuoteEnd(int offset, char quote)
    {
        var index = _pos + offset;
        while (index < _line.Length && _line[index] != quote)
        {
            index += _line[index] == '\\' ? 2 : 1;
        }

        return Math.Min(index + 1, _line.Length) - _pos;
    }

    /// <summary>Length from the cursor through the closing quote of a verbatim string ("" is an escaped quote), or -1.</summary>
    public int FindVerbatimEnd(int offset)
    {
        for (var index = _pos + offset; index < _line.Length; index++)
        {
            if (_line[index] != '"')
            {
                continue;
            }

            if (index + 1 < _line.Length && _line[index + 1] == '"')
            {
                index++;
                continue;
            }

            Carry = SyntaxCarry.None;
            return index + 1 - _pos;
        }

        return -1;
    }
}
