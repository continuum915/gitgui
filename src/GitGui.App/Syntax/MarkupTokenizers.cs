namespace GitGui.App.Syntax;

/// <summary>
/// XML-like files (XML, XAML/AXAML, project files, HTML, SVG): &lt;!-- comments --&gt; (carried across lines), element
/// names, attribute names and quoted values. Attributes are recognised by "name=" anywhere, so a tag that continues
/// on the next line still colours.
/// </summary>
internal static class MarkupTokenizer
{
    public static void Tokenize(SyntaxScanner scan)
    {
        if (scan.Carry == SyntaxCarry.BlockComment && !scan.EmitUntil("-->", SyntaxKind.Comment, SyntaxCarry.BlockComment, offset: 0))
        {
            return;
        }

        while (!scan.AtEnd)
        {
            ReadToken(scan);
        }
    }

    private static void ReadToken(SyntaxScanner scan)
    {
        if (scan.StartsWith("<!--"))
        {
            scan.EmitUntil("-->", SyntaxKind.Comment, SyntaxCarry.BlockComment);
        }
        else if (scan.Peek() == '<')
        {
            // "<", "</", "<?" or "<!" stay plain; the element name is coloured.
            scan.Skip(scan.Peek(1) is '/' or '?' or '!' ? 2 : 1);
            scan.Emit(NameLength(scan), SyntaxKind.Keyword);
        }
        else if (scan.Peek() is '"' or '\'')
        {
            scan.Emit(scan.FindQuoteEnd(1, scan.Peek()), SyntaxKind.String);
        }
        else
        {
            ReadNameOrSkip(scan);
        }
    }

    private static void ReadNameOrSkip(SyntaxScanner scan)
    {
        var length = NameLength(scan);
        if (length > 0 && scan.NextNonSpace(length) == '=')
        {
            scan.Emit(length, SyntaxKind.Type);
        }
        else
        {
            scan.Skip(Math.Max(length, 1));
        }
    }

    private static int NameLength(SyntaxScanner scan) =>
        char.IsLetter(scan.Peek()) || scan.Peek() == '_' ? scan.CountWhile(c => char.IsLetterOrDigit(c) || c is '_' or ':' or '.' or '-') : 0;
}

/// <summary>
/// Markdown: headings, block quotes, `inline code`, and ``` fenced blocks (carried across lines). Prose stays plain.
/// </summary>
internal static class MarkdownTokenizer
{
    public static void Tokenize(SyntaxScanner scan)
    {
        var indent = scan.CountWhile(char.IsWhiteSpace);
        var fence = scan.StartsWith("```", indent) || scan.StartsWith("~~~", indent);
        if (scan.Carry == SyntaxCarry.Fence || fence)
        {
            // An opening fence starts a code block; a fence inside one ends it.
            var stillOpen = scan.Carry != SyntaxCarry.Fence || !fence;
            scan.EmitToEnd(SyntaxKind.String, stillOpen ? SyntaxCarry.Fence : SyntaxCarry.None);
        }
        else if (scan.Peek(indent) == '#')
        {
            scan.EmitToEnd(SyntaxKind.Keyword);
        }
        else if (scan.Peek(indent) == '>')
        {
            scan.EmitToEnd(SyntaxKind.Comment);
        }
        else
        {
            ReadInlineCode(scan);
        }
    }

    private static void ReadInlineCode(SyntaxScanner scan)
    {
        while (!scan.AtEnd)
        {
            if (scan.Peek() == '`')
            {
                scan.Emit(scan.FindQuoteEnd(1, '`'), SyntaxKind.String);
            }
            else
            {
                scan.Skip(1);
            }
        }
    }
}

/// <summary>Entry point: colours one line of the given language, carrying open constructs to the next line.</summary>
public static class SyntaxHighlighter
{
    /// <summary>Longer lines stay plain: colouring them costs more than it helps (minified files, generated data).</summary>
    public const int MaxLineLength = 2_000;

    public static IReadOnlyList<SyntaxSpan> Tokenize(SyntaxLanguage language, string line, ref SyntaxCarry carry)
    {
        if (language == SyntaxLanguage.Plain || line.Length > MaxLineLength)
        {
            carry = SyntaxCarry.None;
            return Array.Empty<SyntaxSpan>();
        }

        var scan = new SyntaxScanner(line, carry);
        Run(language, scan);
        carry = scan.Carry;
        return scan.Spans;
    }

    private static void Run(SyntaxLanguage language, SyntaxScanner scan)
    {
        switch (language)
        {
            case SyntaxLanguage.CSharp:
                CLikeTokenizer.CSharp.Tokenize(scan);
                break;
            case SyntaxLanguage.JavaScript:
                CLikeTokenizer.JavaScript.Tokenize(scan);
                break;
            case SyntaxLanguage.Json:
                CLikeTokenizer.Json.Tokenize(scan);
                break;
            case SyntaxLanguage.Markup:
                MarkupTokenizer.Tokenize(scan);
                break;
            case SyntaxLanguage.Markdown:
                MarkdownTokenizer.Tokenize(scan);
                break;
        }
    }
}
