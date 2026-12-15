namespace GitGui.App.ViewModels;

/// <summary>
/// The shell: composes the window's regions and nothing else. Feature logic lives in the region view models
/// and the focused view models they host, backed by application workflows.
/// </summary>
public sealed class MainWindowViewModel : ViewModelBase
{
    public MainWindowViewModel(
        ToolbarViewModel toolbar,
        SidebarViewModel sidebar,
        WorkspaceViewModel workspace,
        OverlayViewModel overlay,
        StatusBarViewModel statusBar)
    {
        Toolbar = toolbar;
        Sidebar = sidebar;
        Workspace = workspace;
        Overlay = overlay;
        StatusBar = statusBar;
        Help = new HelpViewModel(overlay, toolbar.Repository);
        Settings = toolbar.Settings = new SettingsViewModel(overlay, new SettingsSources(new GeneralSettingsSources(toolbar.Theme, toolbar.Repository.Folder.Terminal, toolbar.Branches.Actions.SwitchStash), workspace.Changes.Options, workspace.Diff.Layout, workspace.Diff.Whitespace));
        Shortcuts = new WindowShortcuts(overlay, toolbar, sidebar, workspace, Help);
        toolbar.Identities = Settings.Identities = statusBar.Identity.Identities;
        Settings.Identities.Open = () => Settings.OpenAsync(SettingsPage.Identities);
        Menu = new MainMenuViewModel(toolbar, sidebar, workspace, overlay, Help);
        PaletteSources.Attach(toolbar.Palette, toolbar, sidebar, workspace, statusBar.Identity, Help, Settings);
        workspace.AttachStashDetail(sidebar.Lists.Stashes.Detail);
        workspace.Changes.Operation.AttachStashes(sidebar.Lists.Stashes.Actions);
        FollowUps.Attach(toolbar, workspace);

        workspace.History.TagActions = new HistoryTagActions(workspace.History, sidebar.Lists.Tags.Create);
        sidebar.Lists.Tags.CheckOut.CreateBranch = toolbar.Branches.Edit.CreateAt.ShowCommand;
        sidebar.Lists.Tags.CheckOut.SwitchStash = toolbar.Branches.Edit.CreateAt.SwitchStash = toolbar.Branches.Actions.SwitchStash;
        sidebar.Repositories.Menus.CompareWithWorktree = workspace.Compare.Sides.CompareWithWorktreeCommand;

        // A tag in the sidebar: History selects its commit. F5 and window focus read the tags again (one made in a terminal).
        sidebar.Lists.Tags.RevealRequested += (_, commitId) =>
        {
            workspace.ShowHistoryCommand.Execute(null);
            workspace.History.Reveal.Start(commitId, () => { });
        };
        toolbar.Repository.Refreshed += (_, _) => sidebar.Lists.Tags.Reload();
    }

    public ToolbarViewModel Toolbar { get; }

    public SidebarViewModel Sidebar { get; }

    public WorkspaceViewModel Workspace { get; }

    public OverlayViewModel Overlay { get; }

    public StatusBarViewModel StatusBar { get; }

    /// <summary>The window-wide operation state (busy flag, Cancel, latest message).</summary>
    public OperationStateViewModel Status => StatusBar.State;

    public WindowShortcuts Shortcuts { get; }

    /// <summary>The menu bar in the title bar.</summary>
    public MainMenuViewModel Menu { get; }

    /// <summary>The Settings dialog (Ctrl+,).</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>Help: Keyboard shortcuts (F1) and About.</summary>
    public HelpViewModel Help { get; }

    /// <summary>
    /// The window came to the front: refresh the status quietly, and read the identity again (a status that has not changed
    /// publishes nothing, but config may have been edited in a terminal).
    /// </summary>
    public void Activated()
    {
        Toolbar.Repository.FocusRefreshCommand.Execute(null);
        StatusBar.Identity.Reload();
    }

    protected override void OnDisposed()
    {
        // Cancel owned work first so nothing publishes into view models that are being disposed.
        Status.Shutdown();
        Toolbar.Dispose();
        Workspace.Dispose();
        Overlay.Dispose();
        StatusBar.Dispose();
        Status.Dispose();
    }
}
