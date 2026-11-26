using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace GitGui.App.Controls;

/// <summary>
/// Lays out the toolbar's four groups, in this child order: place (repository and branch pickers), sync (Fetch … Stash),
/// branch (Merge, Rebase) and app (Refresh, Settings, palette). One row when they fit: place | sync … branch | app.
/// Otherwise two rows: place … app on top, sync | branch below.
/// </summary>
/// <remarks>
/// <see cref="FirstRowInsetProperty"/> leaves room at the start of row 1 for what sits there outside the panel (the
/// window's sidebar toggle), so row 2 starts at the strip's left edge, under the toggle.
/// Three separators follow the groups as children 5-7: place|sync and branch|app on one row, sync|branch on the second.
/// They sit outside the groups, so a group is as wide in either layout and the choice, made from the width alone, cannot
/// flip back and forth. An unused separator is arranged to an empty rectangle (not hidden, which would re-run layout).
/// </remarks>
public sealed class ToolbarRows : Panel
{
    /// <summary>The first row's band: the 40 px toolbar strip less its 1 px bottom border.</summary>
    public const double RowHeight = 39;

    public const double SecondRowHeight = 36;

    /// <summary>A separator's slot between two groups: 2 px spacing, 6 px margin, a 1 px line, 6 px margin, 2 px spacing.</summary>
    public const double SeparatorSlot = 17;

    /// <summary>The least room left between the sync and branch groups on one row.</summary>
    public const double MinimumGap = 8;

    private const int Groups = 4;

    public static readonly DirectProperty<ToolbarRows, bool> IsTwoRowsProperty =
        AvaloniaProperty.RegisterDirect<ToolbarRows, bool>(nameof(IsTwoRows), rows => rows.IsTwoRows);

    /// <summary>Room kept free at the start of the first row; inherited, so the window can set it on the toolbar view.</summary>
    public static readonly AttachedProperty<double> FirstRowInsetProperty =
        AvaloniaProperty.RegisterAttached<ToolbarRows, Control, double>("FirstRowInset", inherits: true);

    private bool _isTwoRows;

    static ToolbarRows() => AffectsMeasure<ToolbarRows>(FirstRowInsetProperty);

    // Local, so the tab indexes set in ArrangeOverride order the groups.
    public ToolbarRows() => KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);

    public static double GetFirstRowInset(Control control) => control.GetValue(FirstRowInsetProperty);

    public static void SetFirstRowInset(Control control, double value) => control.SetValue(FirstRowInsetProperty, value);

    /// <summary>True when the actions are on a second row.</summary>
    public bool IsTwoRows
    {
        get => _isTwoRows;
        private set => SetAndRaise(IsTwoRowsProperty, ref _isTwoRows, value);
    }

    /// <summary>The width one row needs for groups of these widths.</summary>
    public static double OneRowWidth(double place, double sync, double branch, double app) =>
        place + SeparatorSlot + sync + MinimumGap + branch + SeparatorSlot + app;

    public static bool FitsOneRow(double place, double sync, double branch, double app, double available) =>
        OneRowWidth(place, sync, branch, app) <= available;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
        }

        if (Children.Count != Groups + 3)
        {
            return default;
        }

        var oneRow = Inset + OneRowWidth(WidthOf(0), WidthOf(1), WidthOf(2), WidthOf(3));
        var width = double.IsInfinity(availableSize.Width) ? oneRow : availableSize.Width;
        return new Size(width, oneRow <= width ? RowHeight : RowHeight + SecondRowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != Groups + 3)
        {
            return finalSize;
        }

        IsTwoRows = !FitsOneRow(WidthOf(0), WidthOf(1), WidthOf(2), WidthOf(3), finalSize.Width - Inset);
        var appLeft = finalSize.Width - WidthOf(3);
        Put(Children[0], Inset, 0);
        Put(Children[3], appLeft, 0);
        if (IsTwoRows)
        {
            Put(Children[1], 0, 1);
            Put(Children[2], WidthOf(1) + SeparatorSlot, 1);
            Unused(Children[4]);
            Unused(Children[5]);
            Separate(Children[6], WidthOf(1), 1);
        }
        else
        {
            var branchLeft = appLeft - SeparatorSlot - WidthOf(2);
            Put(Children[1], Inset + WidthOf(0) + SeparatorSlot, 0);
            Put(Children[2], branchLeft, 0);
            Separate(Children[4], Inset + WidthOf(0), 0);
            Separate(Children[5], appLeft - SeparatorSlot, 0);
            Unused(Children[6]);
        }

        // Tab follows what is seen: row 1 left to right, then row 2.
        int[] order = IsTwoRows ? [0, 2, 3, 1] : [0, 1, 2, 3];
        for (var i = 0; i < Groups; i++)
        {
            // A container's tab index only counts when it is a navigation group itself.
            KeyboardNavigation.SetTabNavigation(Children[i], KeyboardNavigationMode.Local);
            KeyboardNavigation.SetTabIndex(Children[i], order[i]);
        }

        return finalSize;
    }

    private static readonly (double Top, double Height) FirstRowBand = (0, RowHeight);

    private static readonly (double Top, double Height) SecondRowBand = (RowHeight, SecondRowHeight);

    private double Inset => GetValue(FirstRowInsetProperty);

    private double WidthOf(int child) => Children[child].DesiredSize.Width;

    private static void Put(Control child, double x, int row)
    {
        var (top, height) = row == 0 ? FirstRowBand : SecondRowBand;
        var size = child.DesiredSize;
        child.Arrange(new Rect(x, top + (height - size.Height) / 2, size.Width, size.Height));
    }

    // A separator's slot starts at `left`; 2 px spacing comes before the separator (its own margins are in its size).
    private static void Separate(Control separator, double left, int row) => Put(separator, left + 2, row);

    private static void Unused(Control separator) => separator.Arrange(default);
}
