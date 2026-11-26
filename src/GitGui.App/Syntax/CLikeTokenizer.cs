namespace GitGui.App.Syntax;

/// <summary>What differs between the C-like languages the diff colours.</summary>
internal sealed record CLikeRules(
    IReadOnlySet<string> Keywords,
    string RawDelimiter,
    bool CSharpStrings,
    bool CapitalizedTypes,
    bool KeysAreTypes);

/// <summary>
/// Line tokenizer for C#, JavaScript/TypeScript and JSON: comments, strings (with the multi-line kinds carried to the
/// next line), keywords, and a type heuristic (a capitalized name not followed by "("). It is a highlighter, not a
/// parser: anything it does not recognise stays plain.
/// </summary>
internal sealed class CLikeTokenizer
{
    public static readonly CLikeTokenizer CSharp = new(new CLikeRules(Words(
        "abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double " +
        "else enum event explicit extern false finally fixed float for foreach get goto if implicit in init int interface internal is " +
        "lock long namespace new null object operator out override params partial private protected public readonly record ref " +
        "required return sbyte sealed set short sizeof stackalloc static string struct switch this throw true try typeof uint ulong " +
        "unchecked unsafe ushort using value var virtual void volatile when where while with yield nint nuint dynamic not and or file scoped"),
        "\"\"\"", CSharpStrings: true, CapitalizedTypes: true, KeysAreTypes: false));

    public static readonly CLikeTokenizer JavaScript = new(new CLikeRules(Words(
        "abstract any as async await boolean break case catch class const constructor continue debugger declare default delete do " +
        "else enum export extends false finally for from function get if implements import in infer instanceof interface keyof let " +
        "module namespace never new null number of private protected public readonly return satisfies set static string super switch " +
        "symbol this throw true try type typeof undefined unknown var void while with yield"),
        "`", CSharpStrings: false, CapitalizedTypes: true, KeysAreTypes: false));

    public static readonly CLikeTokenizer Json = new(new CLikeRules(Words("true false null"),
        string.Empty, CSharpStrings: false, CapitalizedTypes: false, KeysAreTypes: true));

    private readonly CLikeRules _rules;

    private CLikeTokenizer(CLikeRules rules) => _rules = rules;

    public void Tokenize(SyntaxScanner scan)
    {
        if (!ContinueCarry(scan))
        {
            return;
        }

        while (!scan.AtEnd)
        {
            ReadToken(scan);
        }
    }

    private void ReadToken(SyntaxScanner scan)
    {
        if (scan.StartsWith("//"))
        {
            scan.EmitToEnd(SyntaxKind.Comment);
        }
        else if (scan.StartsWith("/*"))
        {
            scan.EmitUntil("*/", SyntaxKind.Comment, SyntaxCarry.BlockComment);
        }
        else if (!TryReadString(scan))
        {
            ReadWordOrSkip(scan);
        }
    }

    // Finishes a comment or string left open by the previous line. False when it is still open at the end of this line.
    private bool ContinueCarry(SyntaxScanner scan) => scan.Carry switch
    {
        SyntaxCarry.BlockComment => scan.EmitUntil("*/", SyntaxKind.Comment, SyntaxCarry.BlockComment, offset: 0),
        SyntaxCarry.VerbatimString => ReadVerbatim(scan, 0),
        SyntaxCarry.RawString => scan.EmitUntil(_rules.RawDelimiter, SyntaxKind.String, SyntaxCarry.RawString, offset: 0),
        _ => true
    };

    private bool TryReadString(SyntaxScanner scan)
    {
        var prefix = _rules.CSharpStrings ? scan.CountWhile(c => c is '$' or '@') : 0;
        var quote = scan.Peek(prefix);
        if (quote is not ('"' or '\'' or '`'))
        {
            return false;
        }

        if (_rules.RawDelimiter.Length > 0 && scan.StartsWith(_rules.RawDelimiter, prefix))
        {
            scan.EmitUntil(_rules.RawDelimiter, SyntaxKind.String, SyntaxCarry.RawString, offset: prefix + _rules.RawDelimiter.Length);
        }
        else if (_rules.CSharpStrings && quote == '"' && scan.Slice(0, prefix).Contains('@'))
        {
            ReadVerbatim(scan, prefix + 1);
        }
        else
        {
            ReadQuoted(scan, prefix, quote);
        }

        return true;
    }

    // "…" or '…' with backslash escapes, ending at the line's end if unterminated. In JSON a string before ':' is a key.
    private void ReadQuoted(SyntaxScanner scan, int prefix, char quote)
    {
        var end = scan.FindQuoteEnd(prefix + 1, quote);
        var kind = _rules.KeysAreTypes && scan.NextNonSpace(end) == ':' ? SyntaxKind.Type : SyntaxKind.String;
        scan.Emit(end, kind);
    }

    // @"…" where "" is an escaped quote; still open at the end of the line → carried.
    private static bool ReadVerbatim(SyntaxScanner scan, int offset)
    {
        var end = scan.FindVerbatimEnd(offset);
        if (end < 0)
        {
            scan.EmitToEnd(SyntaxKind.String, SyntaxCarry.VerbatimString);
            return false;
        }

        scan.Emit(end, SyntaxKind.String);
        return true;
    }

    private void ReadWordOrSkip(SyntaxScanner scan)
    {
        var length = scan.CountWhile(c => char.IsLetterOrDigit(c) || c == '_');
        if (length == 0 || char.IsDigit(scan.Peek()))
        {
            scan.Skip(Math.Max(length, 1));
            return;
        }

        var word = scan.Slice(0, length);
        if (_rules.Keywords.Contains(word))
        {
            scan.Emit(length, SyntaxKind.Keyword);
        }
        else if (_rules.CapitalizedTypes && IsTypeName(scan, word, length))
        {
            scan.Emit(length, SyntaxKind.Type);
        }
        else
        {
            scan.Skip(length);
        }
    }

    // A capitalized name is a type unless it is a member (after ".") or a call; after "new" it is a type even with "(".
    private static bool IsTypeName(SyntaxScanner scan, string word, int length) =>
        char.IsUpper(word[0]) && scan.Peek(-1) != '.' && (scan.NextNonSpace(length) != '(' || scan.AfterWord("new"));

    private static HashSet<string> Words(string words) => new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
}
