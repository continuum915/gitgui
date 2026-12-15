using GitGui.Application.Preferences;

namespace GitGui.App.ViewModels;

/// <summary>Hands the preferences read at startup to the view models that show them, without saving them again.</summary>
public static class SavedPreferences
{
    public static void Apply(MainWindowViewModel window, PreferencesResult loaded)
    {
        var (toolbar, workspace) = (window.Toolbar, window.Workspace);
        workspace.Diff.Layout.Apply(loaded.Settings.DiffLayout);
        workspace.Changes.Options.Apply(loaded.Settings.ChangeList);
        workspace.Diff.Whitespace.Apply(loaded.Settings.IgnoreWhitespace);
        toolbar.Repository.Folder.Terminal.Apply(loaded.Settings.Terminal);
        window.Sidebar.Apply(loaded.SidebarHidden);
        window.Sidebar.Repositories.Mode.Apply(loaded.Settings.RepositoryList);
        workspace.Panes.Apply(loaded.PaneWidths);
        toolbar.Palette.Recents.Apply(loaded.RecentCommands);
        toolbar.Branches.Actions.Merge.Apply(loaded.MergeMode);
        toolbar.Branches.Actions.SwitchStash.Apply(loaded.Settings.StashBlockedSwitch, loaded.Settings.StashUntrackedOnSwitch);
        toolbar.Branches.Actions.CherryPick.Apply(loaded.CherryPickSourceLine);
        workspace.Changes.ConflictEditor.Layout.Apply(loaded.ConflictLayout);
        workspace.Changes.Ignore.Apply(loaded.IgnoreDestination);
        workspace.Modes.Blame.Options.Apply(loaded.FileHistory);
    }
}
