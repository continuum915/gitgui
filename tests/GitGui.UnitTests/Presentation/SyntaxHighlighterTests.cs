using GitGui.App.Syntax;
using GitGui.App.ViewModels;

namespace GitGui.UnitTests.Presentation;

/// <summary>The App-local syntax tokenizer used by the diff.</summary>
public sealed class SyntaxHighlighterTests
{
    // "k:public t:Task s:"x" c:// note" — each coloured span as kind:text, in order.
    private static string Show(SyntaxLanguage language, string line) => Show(language, line, SyntaxCarry.None, out _);

    private static string Show(SyntaxLanguage language, string line, SyntaxCarry carryIn, out SyntaxCarry carryOut)
    {
        carryOut = carryIn;
        var spans = SyntaxHighlighter.Tokenize(language, line, ref carryOut);
        return string.Join(" ", spans.Select(span => $"{Letter(span.Kind)}:{line.Substring(span.Start, span.Length)}"));
    }

    private static char Letter(SyntaxKind kind) => kind switch
    {
        SyntaxKind.Keyword => 'k',
        SyntaxKind.Type => 't',
        SyntaxKind.String => 's',
        _ => 'c'
    };

    [Theory]
    [InlineData("src/App/Program.cs", SyntaxLanguage.CSharp)]
    [InlineData("web/app.TSX", SyntaxLanguage.JavaScript)]
    [InlineData("appsettings.Development.json", SyntaxLanguage.Json)]
    [InlineData("src/Views/MainWindow.axaml", SyntaxLanguage.Markup)]
    [InlineData("GitGui.App.csproj", SyntaxLanguage.Markup)]
    [InlineData("docs/README.md", SyntaxLanguage.Markdown)]
    [InlineData("Makefile", SyntaxLanguage.Plain)]
    [InlineData(".gitignore", SyntaxLanguage.Plain)]
    [InlineData("tools/run.py", SyntaxLanguage.Plain)]
    [InlineData(null, SyntaxLanguage.Plain)]
    public void The_language_comes_from_the_extension_and_unknown_files_stay_plain(string? path, SyntaxLanguage expected) =>
        Assert.Equal(expected, SyntaxLanguages.FromPath(path));

    [Fact]
    public void CSharp_colours_keywords_types_strings_and_comments()
    {
        Assert.Equal(
            "k:public k:async t:Task t:Result t:Transfer s:\"limit\" c:// checked",
            Show(SyntaxLanguage.CSharp, "public async Task<Result<Transfer>> Run() => Fail(\"limit\"); // checked"));
        Assert.Equal("k:var s:'\\'' s:$\"{a}\\\"b\"", Show(SyntaxLanguage.CSharp, "var c = '\\''; f($\"{a}\\\"b\");"));
        Assert.Equal(string.Empty, Show(SyntaxLanguage.CSharp, "x = 42 + y1;"));
        // Members after "." are not types; a constructor after "new" is, even though "(" follows.
        Assert.Equal(
            "k:throw k:new t:AccountNotFoundException k:var t:Result",
            Show(SyntaxLanguage.CSharp, "throw new AccountNotFoundException(request.SourceId); var r = Result.Fail(x.Amount);"));
        Assert.Equal(string.Empty, Show(SyntaxLanguage.JavaScript, "renew Make(1)")); // "new" must be a whole word
    }

    [Fact]
    public void CSharp_block_comments_and_verbatim_strings_carry_to_the_next_line()
    {
        Assert.Equal("k:var c:/* starts", Show(SyntaxLanguage.CSharp, "var a = 1; /* starts", SyntaxCarry.None, out var carry));
        Assert.Equal(SyntaxCarry.BlockComment, carry);
        Assert.Equal("c:still */ k:return", Show(SyntaxLanguage.CSharp, "still */ return b;", carry, out carry));
        Assert.Equal(SyntaxCarry.None, carry);

        Assert.Equal("s:@\"C:\\dir", Show(SyntaxLanguage.CSharp, "@\"C:\\dir", SyntaxCarry.None, out carry));
        Assert.Equal(SyntaxCarry.VerbatimString, carry);
        Assert.Equal("s:sub \"\"q\"\" end\" k:null", Show(SyntaxLanguage.CSharp, "sub \"\"q\"\" end\" ?? null", carry, out carry));
        Assert.Equal(SyntaxCarry.None, carry);

        Assert.Equal("s:\"\"\"", Show(SyntaxLanguage.CSharp, "\"\"\"", SyntaxCarry.None, out carry));
        Assert.Equal(SyntaxCarry.RawString, carry);
        Assert.Equal("s:  raw \"quoted\"", Show(SyntaxLanguage.CSharp, "  raw \"quoted\"", carry, out carry));
        Assert.Equal(SyntaxCarry.RawString, carry);
    }

    [Fact]
    public void JavaScript_colours_template_strings_across_lines()
    {
        Assert.Equal("k:const s:`hello", Show(SyntaxLanguage.JavaScript, "const s = `hello", SyntaxCarry.None, out var carry));
        Assert.Equal(SyntaxCarry.RawString, carry);
        Assert.Equal("s:world` k:export t:Widget", Show(SyntaxLanguage.JavaScript, "world`; export Widget;", carry, out carry));
        Assert.Equal(SyntaxCarry.None, carry);
    }

    [Fact]
    public void Json_colours_keys_as_types_and_values_as_strings_or_keywords()
    {
        Assert.Equal("t:\"Logging\" s:\"Debug\" s:\"x\" k:true k:null", Show(SyntaxLanguage.Json, "  \"Logging\": \"Debug\", \"x\" true, null"));
    }

    [Fact]
    public void Markup_colours_elements_attributes_values_and_carries_comments()
    {
        Assert.Equal(
            "k:Button t:Classes s:\"primary\" t:AutomationProperties.Name s:'Commit' k:Button",
            Show(SyntaxLanguage.Markup, "<Button Classes=\"primary\" AutomationProperties.Name='Commit'></Button>"));
        Assert.Equal("t:IsVisible s:\"{Binding X}\"", Show(SyntaxLanguage.Markup, "    IsVisible=\"{Binding X}\" />"));
        Assert.Equal("c:<!-- open", Show(SyntaxLanguage.Markup, "<!-- open", SyntaxCarry.None, out var carry));
        Assert.Equal("c:done --> k:Grid", Show(SyntaxLanguage.Markup, "done --> <Grid>", carry, out carry));
        Assert.Equal(SyntaxCarry.None, carry);
    }

    [Fact]
    public void Markdown_colours_headings_quotes_inline_code_and_fenced_blocks()
    {
        Assert.Equal("k:## Usage", Show(SyntaxLanguage.Markdown, "## Usage"));
        Assert.Equal("c:> note", Show(SyntaxLanguage.Markdown, "> note"));
        Assert.Equal("s:`dotnet run`", Show(SyntaxLanguage.Markdown, "Run `dotnet run` now"));
        Assert.Equal("s:```bash", Show(SyntaxLanguage.Markdown, "```bash", SyntaxCarry.None, out var carry));
        Assert.Equal(SyntaxCarry.Fence, carry);
        Assert.Equal("s:git status", Show(SyntaxLanguage.Markdown, "git status", carry, out carry));
        Assert.Equal("s:```", Show(SyntaxLanguage.Markdown, "```", carry, out carry));
        Assert.Equal(SyntaxCarry.None, carry);
    }

    [Fact]
    public void Plain_files_and_very_long_lines_are_not_coloured()
    {
        Assert.Equal(string.Empty, Show(SyntaxLanguage.Plain, "public class X"));
        var carry = SyntaxCarry.BlockComment;
        Assert.Empty(SyntaxHighlighter.Tokenize(SyntaxLanguage.CSharp, "public " + new string('x', SyntaxHighlighter.MaxLineLength), ref carry));
        Assert.Equal(SyntaxCarry.None, carry);
    }

    [Fact]
    public void In_a_diff_each_side_carries_its_own_comment_state_and_hunks_start_fresh()
    {
        const string text = "@@ -1,3 +1,3 @@\n-/* old comment opens\n+int added;\n context */ int x;\n@@ -9 +9 @@\n */ still code\n";

        var lines = DiffLines.Parse(text, SyntaxLanguage.CSharp).Lines;

        // The added line is not inside the comment the removed line opened.
        Assert.Contains(lines[1].Spans, span => span.Kind == SyntaxKind.Keyword);
        // The context line follows the new side (no open comment), so "*/" is not treated as a comment end.
        Assert.DoesNotContain(lines[2].Spans, span => span.Kind == SyntaxKind.Comment);
        // A new hunk starts with nothing open.
        Assert.DoesNotContain(lines[3].Spans, span => span.Kind == SyntaxKind.Comment);
        Assert.All(DiffLines.Parse(text).Lines, line => Assert.Empty(line.Spans));
    }
}
