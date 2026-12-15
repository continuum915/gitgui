using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>The window's global key bindings, each ignored while a dialog is open (Esc is not gated).</summary>
public sealed class WindowShortcuts
{
    public WindowShortcuts(OverlayViewModel overlay, ToolbarViewModel toolbar, SidebarViewModel sidebar, WorkspaceViewModel workspace, HelpViewModel help)
    {
        ShowShortcuts = overlay.Gate(help.ShowShortcutsCommand);
        OpenSettings = overlay.Gate(new RelayCommand(() => toolbar.Settings?.OpenCommand.Execute(null)));
        Refresh = overlay.Gate(toolbar.Repository.RefreshCommand);
        OpenInExplorer = overlay.Gate(toolbar.Repository.Folder.OpenInExplorerCommand);
        OpenInTerminal = overlay.Gate(toolbar.Repository.Folder.OpenInTerminalCommand);
        ToggleSidebar = overlay.Gate(sidebar.ToggleCommand);
        ToggleRepositoryList = overlay.Gate(sidebar.Repositories.Mode.ToggleCommand);
        FilterRepositories = overlay.Gate(sidebar.Repositories.FocusFilterCommand);
        ShowChanges = overlay.Gate(workspace.ShowChangesCommand);
        ShowHistory = overlay.Gate(workspace.ShowHistoryCommand);
        ShowCompare = overlay.Gate(workspace.ShowCompareCommand);
        ShowFile = overlay.Gate(workspace.File.ShowCommand);
        ToggleBlame = overlay.Gate(new RelayCommand(() =>
        {
            if (workspace.IsFile)
            {
                workspace.Modes.Blame.Options.ToggleCommand.Execute(null);
            }
        }));
        OpenPalette = overlay.Gate(toolbar.Palette.OpenCommand);
        NextConflict = overlay.Gate(workspace.Changes.ConflictEditor.NextCommand);
        PreviousConflict = overlay.Gate(workspace.Changes.ConflictEditor.PreviousCommand);

        // Opening a dialog closes the pickers, so the order is: dialog, then an open picker, then ticked diff lines, then the toast.
        Escape = new RelayCommand(() =>
        {
            if (overlay.IsOpen || !(toolbar.ClosePickers() || workspace.Compare.Sides.ClosePickers() || ClearTickedLines(workspace)))
            {
                overlay.DismissCommand.Execute(null);
            }
        });
    }

    public ICommand Refresh { get; }

    /// <summary>F1: the Keyboard shortcuts dialog.</summary>
    public ICommand ShowShortcuts { get; }

    /// <summary>Ctrl+,: the Settings dialog.</summary>
    public ICommand OpenSettings { get; }

    public ICommand OpenInExplorer { get; }

    public ICommand OpenInTerminal { get; }

    public ICommand ToggleSidebar { get; }

    /// <summary>Ctrl+Shift+B: hides the repository list, or shows it expanded.</summary>
    public ICommand ToggleRepositoryList { get; }

    /// <summary>Ctrl+E: shows the repository list and puts the caret in its filter.</summary>
    public ICommand FilterRepositories { get; }

    public ICommand ShowChanges { get; }

    public ICommand ShowHistory { get; }

    public ICommand ShowCompare { get; }

    /// <summary>Ctrl+4: the File tab, while a file is open.</summary>
    public ICommand ShowFile { get; }

    /// <summary>Alt+B in the File tab: Diff ↔ Blame.</summary>
    public ICommand ToggleBlame { get; }

    /// <summary>Ctrl+K: opens the command palette.</summary>
    public ICommand OpenPalette { get; }

    /// <summary>F8: the next open conflict region, then the next conflicted file.</summary>
    public ICommand NextConflict { get; }

    /// <summary>Shift+F8: the previous open conflict region.</summary>
    public ICommand PreviousConflict { get; }

    /// <summary>Esc: closes the dialog, else an open picker, else unticks the diff's lines, else the toast.</summary>
    public ICommand Escape { get; }

    private static bool ClearTickedLines(WorkspaceViewModel workspace)
    {
        var picker = workspace.Diff.Hunks.Picker;
        if (picker.Hunk is null)
        {
            return false;
        }

        picker.Clear();
        return true;
    }
}
