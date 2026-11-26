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
        Shortcuts = new WindowShortcuts(overlay, toolbar, sidebar, workspace);
        toolbar.Identities = statusBar.Identity.Identities;
        PaletteSources.Attach(toolbar.Palette, toolbar, sidebar, workspace, statusBar.Identity);
        workspace.AttachStashDetail(sidebar.Lists.Stashes.Detail);
        FollowUps.Attach(toolbar, workspace);
    }

    public ToolbarViewModel Toolbar { get; }

    public SidebarViewModel Sidebar { get; }

    public WorkspaceViewModel Workspace { get; }

    public OverlayViewModel Overlay { get; }

    public StatusBarViewModel StatusBar { get; }

    /// <summary>The window-wide operation state (busy flag, Cancel, latest message).</summary>
    public OperationStateViewModel Status => StatusBar.State;

    public WindowShortcuts Shortcuts { get; }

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
