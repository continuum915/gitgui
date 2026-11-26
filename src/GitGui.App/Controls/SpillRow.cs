using Avalonia;
using Avalonia.Controls;

namespace GitGui.App.Controls;

/// <summary>
/// A header line of two children: what is shown (left, may shrink to <see cref="InfoMinWidth"/>) and its actions (right,
/// never shrink). When the actions would leave the first child less than that, they move to a second line under it, so
/// nothing overlaps in a narrow pane; there they get the full width, so a wrapping panel of actions can wrap again
/// (the diff header: badge, path, side and counts next to Unified/Split/Discard/Stage).
/// </summary>
public sealed class SpillRow : Panel
{
    /// <summary>Room between the two children on one line.</summary>
    public const double Gap = 12;

    /// <summary>Space above, between and below the two lines when the actions have moved down.</summary>
    public const double LineSpacing = 6;

    public static readonly StyledProperty<double> InfoMinWidthProperty =
        AvaloniaProperty.Register<SpillRow, double>(nameof(InfoMinWidth), 160);

    public static readonly DirectProperty<SpillRow, bool> IsSpilledProperty =
        AvaloniaProperty.RegisterDirect<SpillRow, bool>(nameof(IsSpilled), row => row.IsSpilled);

    private bool _isSpilled;
    private double _infoNatural;
    private double _actionsNatural;

    static SpillRow() => AffectsMeasure<SpillRow>(InfoMinWidthProperty);

    /// <summary>The least width the first child keeps beside the actions (less if it needs less).</summary>
    public double InfoMinWidth
    {
        get => GetValue(InfoMinWidthProperty);
        set => SetValue(InfoMinWidthProperty, value);
    }

    /// <summary>True when the actions are on a line of their own.</summary>
    public bool IsSpilled
    {
        get => _isSpilled;
        private set => SetAndRaise(IsSpilledProperty, ref _isSpilled, value);
    }

    /// <summary>Whether actions this wide fit beside a first child of this natural width.</summary>
    public static bool FitsOneLine(double infoNatural, double actions, double infoMin, double available) =>
        actions + Gap + Math.Min(infoNatural, infoMin) <= available;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2)
        {
            return default;
        }

        var (info, actions) = (Children[0], Children[1]);
        actions.Measure(Size.Infinity);
        info.Measure(Size.Infinity);
        _actionsNatural = actions.DesiredSize.Width;
        _infoNatural = info.DesiredSize.Width;
        var width = availableSize.Width;
        if (double.IsInfinity(width))
        {
            return new Size(_infoNatural + Gap + actions.DesiredSize.Width, Math.Max(info.DesiredSize.Height, actions.DesiredSize.Height));
        }

        if (FitsOneLine(_infoNatural, actions.DesiredSize.Width, InfoMinWidth, width))
        {
            info.Measure(new Size(width - actions.DesiredSize.Width - Gap, availableSize.Height));
            return new Size(width, Math.Max(info.DesiredSize.Height, actions.DesiredSize.Height));
        }

        // On their own line the actions may wrap again (a WrapPanel) when even that line is too short for them.
        info.Measure(new Size(width, double.PositiveInfinity));
        actions.Measure(new Size(width, double.PositiveInfinity));
        return new Size(width, info.DesiredSize.Height + actions.DesiredSize.Height + 3 * LineSpacing);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 2)
        {
            return finalSize;
        }

        var (info, actions) = (Children[0], Children[1]);
        var (infoSize, actionsSize) = (info.DesiredSize, actions.DesiredSize);
        IsSpilled = !FitsOneLine(_infoNatural, _actionsNatural, InfoMinWidth, finalSize.Width);
        if (IsSpilled)
        {
            info.Arrange(new Rect(0, LineSpacing, finalSize.Width, infoSize.Height));
            actions.Arrange(new Rect(0, 2 * LineSpacing + infoSize.Height, finalSize.Width, actionsSize.Height));
        }
        else
        {
            var infoWidth = Math.Max(0, finalSize.Width - actionsSize.Width - Gap);
            info.Arrange(new Rect(0, (finalSize.Height - infoSize.Height) / 2, infoWidth, infoSize.Height));
            actions.Arrange(new Rect(finalSize.Width - actionsSize.Width, (finalSize.Height - actionsSize.Height) / 2, actionsSize.Width, actionsSize.Height));
        }

        return finalSize;
    }
}
