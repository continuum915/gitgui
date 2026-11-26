namespace GitGui.App.Syntax;

/// <summary>What a coloured span is. Anything not covered by a span is plain text.</summary>
public enum SyntaxKind
{
    Keyword,
    Type,
    String,
    Comment
}

/// <summary>A coloured part of one line: <see cref="Start"/> and <see cref="Length"/> are character offsets.</summary>
public readonly record struct SyntaxSpan(int Start, int Length, SyntaxKind Kind);

/// <summary>Languages the diff colours. Unknown files stay plain.</summary>
public enum SyntaxLanguage
{
    Plain,
    CSharp,
    JavaScript,
    Json,
    Markup,
    Markdown
}

/// <summary>A construct still open at the end of a line, carried to the next line of the same side of a hunk.</summary>
public enum SyntaxCarry
{
    None,

    /// <summary>/* … */ in C-like languages, &lt;!-- … --&gt; in markup.</summary>
    BlockComment,

    /// <summary>C# @"…" (where "" is an escaped quote).</summary>
    VerbatimString,

    /// <summary>C# """…""" raw strings and JS `…` template strings.</summary>
    RawString,

    /// <summary>A Markdown ``` fence.</summary>
    Fence
}

public static class SyntaxLanguages
{
    private static readonly Dictionary<string, SyntaxLanguage> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = SyntaxLanguage.CSharp,
        [".csx"] = SyntaxLanguage.CSharp,
        [".js"] = SyntaxLanguage.JavaScript,
        [".mjs"] = SyntaxLanguage.JavaScript,
        [".cjs"] = SyntaxLanguage.JavaScript,
        [".jsx"] = SyntaxLanguage.JavaScript,
        [".ts"] = SyntaxLanguage.JavaScript,
        [".tsx"] = SyntaxLanguage.JavaScript,
        [".json"] = SyntaxLanguage.Json,
        [".jsonc"] = SyntaxLanguage.Json,
        [".xml"] = SyntaxLanguage.Markup,
        [".axaml"] = SyntaxLanguage.Markup,
        [".xaml"] = SyntaxLanguage.Markup,
        [".csproj"] = SyntaxLanguage.Markup,
        [".props"] = SyntaxLanguage.Markup,
        [".targets"] = SyntaxLanguage.Markup,
        [".config"] = SyntaxLanguage.Markup,
        [".html"] = SyntaxLanguage.Markup,
        [".htm"] = SyntaxLanguage.Markup,
        [".svg"] = SyntaxLanguage.Markup,
        [".md"] = SyntaxLanguage.Markdown,
        [".markdown"] = SyntaxLanguage.Markdown
    };

    /// <summary>Chooses by the file's extension (Git paths use '/'); unknown or missing extensions are plain.</summary>
    public static SyntaxLanguage FromPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return SyntaxLanguage.Plain;
        }

        var name = path[(path.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? SyntaxLanguage.Plain : ByExtension.GetValueOrDefault(name[dot..], SyntaxLanguage.Plain);
    }
}
