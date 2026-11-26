using Avalonia.Data.Converters;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>
/// A History row's "Edit commits from here…" tooltip: [actions, row, commit count] → the reason it is unavailable or what
/// it does. The count is there so the tooltip is read again when more of History loads.
/// </summary>
public static class HistoryEditTooltip
{
    public static IMultiValueConverter Converter { get; } = new FuncMultiValueConverter<object?, string>(values =>
    {
        var list = values.ToList();
        return list.Count > 1 && list[0] is HistoryEditActions actions ? actions.Tooltip(list[1] as CommitRowViewModel) : string.Empty;
    });
}
