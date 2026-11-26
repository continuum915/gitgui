using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using GitGui.App.Palette;

namespace GitGui.App.Controls;

/// <summary>A label with the characters a filter matched in bold (the command palette's rows).</summary>
public sealed class MatchText : TextBlock
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<MatchText, string?>(nameof(Label));

    public static readonly StyledProperty<IReadOnlyList<MatchRange>?> RangesProperty =
        AvaloniaProperty.Register<MatchText, IReadOnlyList<MatchRange>?>(nameof(Ranges));

    static MatchText()
    {
        LabelProperty.Changed.AddClassHandler<MatchText>((text, _) => text.Rebuild());
        RangesProperty.Changed.AddClassHandler<MatchText>((text, _) => text.Rebuild());
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public IReadOnlyList<MatchRange>? Ranges
    {
        get => GetValue(RangesProperty);
        set => SetValue(RangesProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    private void Rebuild()
    {
        var label = Label ?? string.Empty;
        if (Ranges is not { Count: > 0 } ranges)
        {
            Inlines = null;
            Text = label;
            return;
        }

        var inlines = new InlineCollection();
        var at = 0;
        foreach (var range in ranges.Where(range => range.Start >= at && range.Start + range.Length <= label.Length))
        {
            if (range.Start > at)
            {
                inlines.Add(new Run(label[at..range.Start]));
            }

            inlines.Add(new Run(label.Substring(range.Start, range.Length)) { FontWeight = FontWeight.Bold });
            at = range.Start + range.Length;
        }

        if (at < label.Length)
        {
            inlines.Add(new Run(label[at..]));
        }

        Text = null;
        Inlines = inlines;
    }
}
