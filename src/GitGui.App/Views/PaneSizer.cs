using System.ComponentModel;
using Avalonia.Controls;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>
/// View plumbing for the window's panes: applies the sidebar and middle-pane widths (and their limits) to the grid's
/// columns, swaps the middle width when the mode changes, collapses the sidebar column when it is hidden, and reports
/// where the user left a splitter so it can be remembered. Columns: sidebar, splitter, middle, splitter, main.
/// </summary>
internal sealed class PaneSizer
{
    private readonly Grid _panes;
    private readonly MainWindowViewModel _shell;

    public PaneSizer(Grid panes, MainWindowViewModel shell)
    {
        _panes = panes;
        _shell = shell;
        foreach (var splitter in panes.Children.OfType<GridSplitter>())
        {
            splitter.DragCompleted += (_, _) => Remember();
        }

        shell.Workspace.PropertyChanged += OnChanged;
        shell.Sidebar.PropertyChanged += OnChanged;
    }

    private PaneLayoutViewModel Layout => _shell.Workspace.Panes;

    private ColumnDefinition Sidebar => _panes.ColumnDefinitions[0];

    private ColumnDefinition SidebarSplitter => _panes.ColumnDefinitions[1];

    private ColumnDefinition Middle => _panes.ColumnDefinitions[2];

    /// <summary>Sets every column from the current widths, mode and sidebar visibility.</summary>
    public void Apply()
    {
        var visible = _shell.Sidebar.IsVisible;
        var sidebar = PaneLayoutViewModel.SidebarLimits;
        Sidebar.MinWidth = visible ? sidebar.Min : 0;
        Sidebar.MaxWidth = visible ? sidebar.Max : 0;
        Sidebar.Width = new GridLength(visible ? Layout.SidebarWidth : 0);
        SidebarSplitter.Width = new GridLength(visible ? 1 : 0);

        var (width, limits) = Layout.Middle(_shell.Workspace.Modes.Mode);
        Middle.MinWidth = limits.Min;
        Middle.MaxWidth = limits.Max;
        Middle.Width = new GridLength(width);
    }

    // After a drag: remember both panes (the drag may have moved either), then snap to the clamped values.
    private void Remember()
    {
        Layout.Remember(_shell.Sidebar.IsVisible ? Sidebar.ActualWidth : null, Middle.ActualWidth, _shell.Workspace.Modes.Mode);
        Apply();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceViewModel.IsHistory) or nameof(WorkspaceViewModel.IsCompare) or nameof(WorkspaceViewModel.IsFile) or nameof(SidebarViewModel.IsVisible))
        {
            Apply();
        }
    }
}
