using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>
/// Toolbar plumbing only: the settings popup toggle, focus and keys for the filter boxes of the branch picker and
/// the command palette, and the keys that open a repository-menu row's group menu.
/// </summary>
public partial class ToolbarView : UserControl
{
    public ToolbarView()
    {
        InitializeComponent();

        // A picker opens with the cursor in its filter, whether from the toolbar, the sidebar's "+" or Ctrl+K.
        BranchPopup.Opened += (_, _) => Dispatcher.UIThread.Post(() => BranchFilterBox.Focus(), DispatcherPriority.Input);
        PalettePopup.Opened += (_, _) => Dispatcher.UIThread.Post(() => PaletteFilterBox.Focus(), DispatcherPriority.Input);

        // Tunnel, so the text box does not use ↑/↓/Enter first. Esc is handled here because a popup is its own window.
        BranchFilterBox.AddHandler(KeyDownEvent, OnBranchKeyDown, RoutingStrategies.Tunnel);
        PaletteFilterBox.AddHandler(KeyDownEvent, OnPaletteKeyDown, RoutingStrategies.Tunnel);
        GroupList.KeyDown += OpenRowMenuFromKeyboard;
        RecentList.KeyDown += OpenRowMenuFromKeyboard;
    }

    // Shift+F10 or the Menu key opens the focused row's menu under it, as History and sidebar rows do; a right-click opens it at the pointer.
    private void OpenRowMenuFromKeyboard(object? sender, KeyEventArgs e)
    {
        var asked = e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);
        var row = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault(button => button.ContextMenu is not null);
        if (asked && row?.ContextMenu is { } menu)
        {
            menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
            menu.Closed += AtPointerAgain;
            menu.Open(row);
            e.Handled = true;
        }
    }

    private static void AtPointerAgain(object? sender, EventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            menu.Closed -= AtPointerAgain;
            menu.Placement = PlacementMode.Pointer;
        }
    }

    private void OnBranchKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is ToolbarViewModel { BranchFilter: var filter })
        {
            e.Handled = Handle(e.Key, filter.Move, () => filter.ActivateHighlightedCommand.Execute(null), () => filter.Branches.IsOpen = false);
        }
    }

    private void OnPaletteKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is ToolbarViewModel { Palette: var palette })
        {
            e.Handled = Handle(e.Key, palette.Move, () => palette.RunHighlightedCommand.Execute(null), () => palette.IsOpen = false);
        }
    }

    private static bool Handle(Key key, Action<int> move, Action activate, Action close)
    {
        switch (key)
        {
            case Key.Down:
                move(1);
                return true;
            case Key.Up:
                move(-1);
                return true;
            case Key.Enter:
                activate();
                return true;
            case Key.Escape:
                close();
                return true;
            default:
                return false;
        }
    }

    private void SettingsButton_OnClick(object? sender, RoutedEventArgs e) => SettingsPopup.IsOpen = !SettingsPopup.IsOpen;

    // A settings entry that opens a dialog closes the popup first.
    private void SettingsItem_OnClick(object? sender, RoutedEventArgs e) => SettingsPopup.IsOpen = false;

    // Opening Explorer moves focus to another app, so the picker closes first instead of staying open behind it.
    private void PickerRow_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolbarViewModel toolbar)
        {
            toolbar.Picker.CloseCommand.Execute(null);
        }
    }
}
