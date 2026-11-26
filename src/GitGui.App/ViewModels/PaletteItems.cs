using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.App.Palette;

namespace GitGui.App.ViewModels;

/// <summary>
/// Something the palette can run: a label in a section, the existing command it runs (with its parameter), an optional
/// dim detail, a marker before the label (a status letter), a shortcut hint, words it can also be found by, and why it
/// is unavailable when the command cannot run. A path label is matched file name first.
/// </summary>
public sealed record PaletteItem(string Section, string Label, ICommand Command)
{
    public object? Parameter { get; init; }

    public string? Detail { get; init; }

    public string? Marker { get; init; }

    public string? Shortcut { get; init; }

    public IReadOnlyList<string> Aliases { get; init; } = [];

    public Func<string?>? Reason { get; init; }

    public bool IsPath { get; init; }

    /// <summary>Set for commands: running the item from the palette records it under this key as recently used.</summary>
    public string? RecentKey { get; init; }

    public PaletteMatch? MatchAgainst(string filter) =>
        IsPath ? PaletteMatcher.MatchPath(Label, filter) : PaletteMatcher.Match(Label, Aliases, filter);
}

/// <summary>
/// One section's items, read again on every open and keystroke. <see cref="Load"/> (optional) fetches data the items
/// need when the palette opens; the palette re-reads its sources when it finishes. With an empty filter, at most
/// <see cref="EmptyFilterLimit"/> rows are shown.
/// </summary>
public sealed record PaletteSource(Func<IEnumerable<PaletteItem>> Items)
{
    public Func<Task>? Load { get; init; }

    public int? EmptyFilterLimit { get; init; }

    /// <summary>With text in the filter, at most this many of the best matches are shown (unlimited when null).</summary>
    public int? FilteredLimit { get; init; }

    /// <summary>Shown only while the filter is empty (the Recent section).</summary>
    public bool OnlyWhenEmpty { get; init; }
}

/// <summary>A section title between the palette's rows.</summary>
public sealed record PaletteHeader(string Title)
{
    public string Caption => Title.ToUpperInvariant();
}

/// <summary>A matched item in the palette, with its bold ranges and whether it can run now.</summary>
public sealed partial class PaletteRow : ObservableObject
{
    [ObservableProperty]
    private bool _isHighlighted;

    public PaletteRow(PaletteItem item, PaletteMatch match)
    {
        Item = item;
        Ranges = match.Ranges;
        IsEnabled = item.Command.CanExecute(item.Parameter);
        Tooltip = IsEnabled ? item.Detail : item.Reason?.Invoke() ?? "Not available right now";
    }

    public PaletteItem Item { get; }

    public string Label => Item.Label;

    public IReadOnlyList<MatchRange> Ranges { get; }

    public bool IsEnabled { get; }

    public string? Tooltip { get; }
}
