using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Input;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

public partial class HistoryPaneView : UserControl
{
    // Start loading the next page while this much of the list is still below the visible part.
    private const double LoadAhead = 300;

    public HistoryPaneView()
    {
        InitializeComponent();
        CommitList.AddHandler(ScrollViewer.ScrollChangedEvent, (_, e) => LoadMoreNearEnd(e.Source as ScrollViewer));
        CommitList.KeyDown += OpenEditMenuFromKeyboard;
        KeyDown += FocusFilterFromKeyboard;
        FilterBox.AddHandler(KeyDownEvent, RemoveLastChip, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is HistoryViewModel history)
            {
                history.Filter.AfterInput = work => Avalonia.Threading.Dispatcher.UIThread.Post(work);
            }
        };
    }

    // Backspace with the caret at the start of the text (nothing selected) removes the last chip.
    private void RemoveLastChip(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Back && e.KeyModifiers == KeyModifiers.None && FilterBox.CaretIndex == 0 && FilterBox.SelectionStart == FilterBox.SelectionEnd
            && DataContext is HistoryViewModel history && history.Filter.RemoveLast())
        {
            e.Handled = true;
        }
    }

    // Ctrl+F (Cmd+F on macOS) anywhere in History puts the cursor in the filter box.
    private void FocusFilterFromKeyboard(object? sender, KeyEventArgs e)
    {
        var command = this.GetPlatformSettings()?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control;
        if (e.Key == Key.F && e.KeyModifiers == command)
        {
            FilterBox.Focus();
            FilterBox.SelectAll();
            e.Handled = true;
        }
    }

    // Shift+F10 or the Menu key opens the selected commit's actions at its row, as a right-click does.
    private void OpenEditMenuFromKeyboard(object? sender, KeyEventArgs e)
    {
        var asked = e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);
        if (asked && CommitList.SelectedItem is { } selected && CommitList.ContextMenu is { } menu)
        {
            menu.PlacementTarget = CommitList.ContainerFromItem(selected);
            menu.Open(CommitList);
            e.Handled = true;
        }
    }

    private void LoadMoreNearEnd(ScrollViewer? scroller)
    {
        if (scroller is null || DataContext is not HistoryViewModel history)
        {
            return;
        }

        var remaining = scroller.Extent.Height - scroller.Offset.Y - scroller.Viewport.Height;
        if (remaining < LoadAhead && scroller.Extent.Height > scroller.Viewport.Height && history.LoadMoreCommand.CanExecute(null))
        {
            history.LoadMoreCommand.Execute(null);
        }
    }
}
