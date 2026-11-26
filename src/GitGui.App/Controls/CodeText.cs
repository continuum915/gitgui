using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using GitGui.App.Syntax;

namespace GitGui.App.Controls;

/// <summary>
/// Selectable code with syntax colouring: <see cref="Code"/> split into runs by <see cref="Spans"/>. Colours come from
/// the theme tokens (SynKeyword, SynType, SynString; comments are Text3 italic), so a theme switch recolours at once.
/// It is styled as a <see cref="SelectableTextBlock"/>.
/// </summary>
public sealed class CodeText : SelectableTextBlock
{
    public static readonly StyledProperty<string?> CodeProperty =
        AvaloniaProperty.Register<CodeText, string?>(nameof(Code));

    public static readonly StyledProperty<IReadOnlyList<SyntaxSpan>?> SpansProperty =
        AvaloniaProperty.Register<CodeText, IReadOnlyList<SyntaxSpan>?>(nameof(Spans));

    static CodeText()
    {
        CodeProperty.Changed.AddClassHandler<CodeText>((text, _) => text.Rebuild());
        SpansProperty.Changed.AddClassHandler<CodeText>((text, _) => text.Rebuild());
    }

    public string? Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    public IReadOnlyList<SyntaxSpan>? Spans
    {
        get => GetValue(SpansProperty);
        set => SetValue(SpansProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    private void Rebuild()
    {
        var code = Code ?? string.Empty;
        if (Spans is not { Count: > 0 } spans)
        {
            Inlines = null;
            Text = code;
            return;
        }

        var inlines = new InlineCollection();
        var at = 0;
        foreach (var span in spans.Where(span => span.Start >= 0 && span.Start + span.Length <= code.Length))
        {
            AddPlain(inlines, code, at, span.Start);
            inlines.Add(Coloured(code.Substring(span.Start, span.Length), span.Kind));
            at = span.Start + span.Length;
        }

        AddPlain(inlines, code, at, code.Length);
        Text = null;
        Inlines = inlines;
    }

    private static void AddPlain(InlineCollection inlines, string code, int from, int to)
    {
        if (to > from)
        {
            inlines.Add(new Run(code[from..to]));
        }
    }

    private Run Coloured(string text, SyntaxKind kind)
    {
        var run = new Run(text);
        run.Bind(TextElement.ForegroundProperty, this.GetResourceObservable(BrushKey(kind)));
        if (kind == SyntaxKind.Comment)
        {
            run.FontStyle = FontStyle.Italic;
        }

        return run;
    }

    private static string BrushKey(SyntaxKind kind) => kind switch
    {
        SyntaxKind.Keyword => "SynKeywordBrush",
        SyntaxKind.Type => "SynTypeBrush",
        SyntaxKind.String => "SynStringBrush",
        _ => "Text3Brush"
    };
}
