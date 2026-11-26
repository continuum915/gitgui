using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace GitGui.App.Views;

public partial class SidebarView : UserControl
{
    public SidebarView()
    {
        InitializeComponent();
        BranchList.KeyDown += OpenBranchMenuFromKeyboard;
        RemoteList.KeyDown += OpenBranchMenuFromKeyboard;
    }

    // Shift+F10 or the Menu key opens the focused branch (or remote branch) row's menu under the row (not at the last pointer position);
    // a right-click afterwards opens it at the pointer again.
    private void OpenBranchMenuFromKeyboard(object? sender, KeyEventArgs e)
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
}
