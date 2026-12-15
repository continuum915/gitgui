using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

public partial class RepositoryListView : UserControl
{
    private RepositoryListViewModel? _list;

    public RepositoryListView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as RepositoryListViewModel);
        DetachedFromVisualTree += (_, _) => Attach(null);
    }

    private void Attach(RepositoryListViewModel? list)
    {
        if (_list is not null)
        {
            _list.FocusFilterRequested -= OnFocusFilterRequested;
        }

        _list = list;
        if (_list is not null)
        {
            _list.FocusFilterRequested += OnFocusFilterRequested;
            _list.Menus.CopyText = CopyAsync;
        }
    }

    // Ctrl+E: the expanded list may only now become visible, so focus once layout has run.
    private void OnFocusFilterRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            FilterBox.Focus();
            FilterBox.SelectAll();
        }, DispatcherPriority.Input);

    private async Task CopyAsync(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    // The row's "…" button opens the same menu as a right-click, under the button.
    private void OpenRowMenu(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button more || more.FindAncestorOfType<Button>() is not { ContextMenu: { } menu } row)
        {
            return;
        }

        menu.Placement = PlacementMode.BottomEdgeAlignedRight;
        menu.PlacementTarget = more;
        menu.Closed += AtPointerAgain;
        menu.Open(row);
        e.Handled = true;
    }

    private static void AtPointerAgain(object? sender, EventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            menu.Closed -= AtPointerAgain;
            menu.Placement = PlacementMode.Pointer;
            menu.PlacementTarget = null;
        }
    }
}
