using GitGui.App.ViewModels;
using GitGui.Application.Sessions;

namespace GitGui.UnitTests.Support;

/// <summary>Builds the window's view models over the real application services, like CompositionRoot.</summary>
internal sealed class Ui
{
    public Ui(bool keepUiContext = false)
    {
        H = new Harness(keepUiContext);
        State = new OperationStateViewModel(H.Coordinator);
        Overlay = new OverlayViewModel(State);
        Remote = new RemoteViewModel(new RemoteWorkflows(H.Fetch, H.Pull, H.Push), H.Sessions, State, new ForcePushViewModel(H.ForcePush, H.Fetch, H.Sessions, State, Overlay),
            new LockFileViewModel(H.LockFiles, H.Sessions, State, Overlay));
        History = new HistoryViewModel(H.History, H.Sessions, State, new CommitDetailsViewModel(H.History));
        Merge = new MergeViewModel(H.Merges, H.Sessions, State, Overlay, H.Preferences);
        Rebase = new RebaseViewModel(H.Rebases, H.Sessions, State, Overlay);
        EditCommits = new RebasePlanViewModel(H.EditCommits, H.Sessions, State, Overlay) { PreviewDelay = (_, _) => Task.CompletedTask };
        CherryPick = new CherryPickViewModel(H.CherryPicks, H.Sessions, State, Overlay, H.Preferences) { PreviewDelay = (_, _) => Task.CompletedTask };
        SwitchStash = new SwitchStashViewModel(H.Preferences, State, Overlay);
        BranchActions = new BranchActionsViewModel(H.BranchChanges, H.Sessions, State, Overlay, new BranchDialogs(Merge, Rebase, EditCommits, CherryPick, SwitchStash));
        BranchDelete = new BranchDeleteViewModel(H.BranchDeletes, H.Sessions, State, Overlay);
        BranchRename = new BranchRenameViewModel(H.BranchEdits, H.Sessions, State, Overlay);
        BranchUpstream = new BranchUpstreamViewModel(H.BranchEdits, H.Sessions, State, Overlay);
        BranchCreateAt = new BranchCreateAtViewModel(H.BranchCreateAts, H.BranchEdits, H.Sessions, State, Overlay);
        RemoteBranchDelete = new RemoteBranchDeleteViewModel(H.RemoteBranchDeletes, H.Sessions, State, Overlay, BranchUpstream);
        Branches = new BranchesViewModel(H.Branches, H.Sessions, State, BranchActions, new BranchEditDialogs(BranchRename, BranchUpstream, BranchDelete, BranchCreateAt, RemoteBranchDelete));
        var folder = new RepositoryFolderWorkflow(H.Sessions, H.Explorer, H.Terminal);
        Bar = new RepositoryBarViewModel(H.Open, H.Sessions, State, new RepositoryFolderViewModel(folder, H.Sessions, State, new TerminalChoiceViewModel(H.Preferences, State, folder)));
        Compare = new CompareViewModel(H.Compares, H.Sessions, State, Bar, new CompareSidesViewModel(H.Compares));
        Discard = new DiscardViewModel(H.Discards, H.Sessions, State, Overlay);
        ConflictEditor = new ConflictEditorHost(H.ConflictEditor, H.Sessions, State, Overlay, new ConflictLayoutViewModel(H.Preferences, State));
        Operation = new OperationBarViewModel(H.Aborts, H.Sessions, State, Overlay, new OperationBarParts(new OperationStepsViewModel(H.Continues, H.Sessions, State, Overlay),
            new ConflictAllFilesViewModel(H.ConflictEditor, ConflictEditor, H.Sessions, State, Overlay), Discard));
        ConflictActions = new ConflictActionsViewModel(H.Conflicts, H.Sessions, State, Overlay);
        Changes = new ChangesViewModel(H.Sessions, H.Changes, State, new ChangeActions(Discard, Operation, ConflictActions, ConflictEditor, new ChangeListOptionsViewModel(H.Preferences, State)), new IgnoreViewModel(H.Ignore, H.Sessions, State, Overlay, H.Preferences));
        FileHistory = new FileHistoryViewModel(new FileHistoryReader(H.Files, H.Sessions, State, Bar));
        var whitespace = new DiffWhitespaceViewModel(H.Preferences, State, H.Whitespace);
        Blame = new BlameViewModel(FileHistory, new FileViewOptionsViewModel(H.Preferences, State, whitespace), State);
        Diff = new DiffViewModel(new DiffSources(H.Diffs, H.History, H.Stashes, H.Compares, H.Files), new DiffLayoutViewModel(H.Preferences, State), new HunkActionsViewModel(H.Hunks, H.Sessions, State, Overlay), whitespace);
        Commit = new CommitViewModel(H.Commits, H.Drafts, H.Sessions, State, new AmendViewModel(H.Commits, H.Sessions, State, Overlay));
        Theme = new ThemeViewModel(H.Preferences, State);
        Revert = new RevertViewModel(H.Reverts, H.Sessions, State, Overlay);
        Reset = new ResetViewModel(H.Resets, H.Sessions, State, Overlay);
        Workspace = new WorkspaceViewModel(Changes, Commit, new WorkspaceModes(History, Compare, new CommitActionDialogs(Revert, Reset), FileHistory, Blame), Diff, new PaneLayoutViewModel(H.Preferences, State));
        Create = new RepositoryCreateViewModel(H.CreateWorkflow, H.RemoteRepositories, Bar, Overlay, State);
        WorktreeAdd = new WorktreeAddViewModel(H.WorktreeChanges, H.Sessions, Branches, State, Overlay);
        WorktreeActions = new WorktreeActionsViewModel(H.WorktreeChanges, H.Sessions, State, Overlay, WorktreeAdd);
        Worktrees = new WorktreeListViewModel(H.WorktreeReads, H.Sessions, State, Bar, WorktreeActions);
        Groups = new RepositoryGroupsViewModel(H.Groups, Bar, State, Overlay, Worktrees);
        MenuLists = new RepositoryMenuListsViewModel(Bar, Worktrees, State, Groups);
        Picker = new RepositoryPickerViewModel(Bar, Overlay, State, Create, MenuLists);
        BranchFilter = new BranchFilterViewModel(Branches, Bar, State);
        Palette = new CommandPaletteViewModel(new PaletteRecentsViewModel(H.Preferences, State), State.Report);
        Toolbar = new ToolbarViewModel(Picker, BranchFilter, Remote, Theme, Palette);
        StashActions = new StashActionsViewModel(H.StashChanges, H.Sessions, State, Overlay);
        Stashes = new StashesViewModel(H.Stashes, H.Sessions, State, StashActions);
        Repositories = new RepositoryListViewModel(MenuLists, H.Preferences, State);
        SidebarLists = new SidebarListsViewModel(H.Sessions, State, Branches, Bar, new SidebarSections(Stashes, Worktrees, new TagListViewModel(H.TagReads, H.Sessions, State, Overlay), Repositories));
        Sidebar = new SidebarViewModel(Bar, Workspace, SidebarLists, H.Preferences, State);
        Identities = new IdentitiesViewModel(H.SavedIdentities, State);
        Identity = new IdentityChipViewModel(H.Identities, H.Sessions, State, Overlay, Identities);
        StatusBar = new StatusBarViewModel(H.Sessions, State, Remote, new OperationProgressViewModel(H.Coordinator, State, Overlay, Time), Identity);
        Shell = new MainWindowViewModel(Toolbar, Sidebar, Workspace, Overlay, StatusBar);
    }

    public Harness H { get; }

    /// <summary>The status bar's clock: its "no response" timer fires only when a test advances it.</summary>
    public ManualTime Time { get; } = new();

    public OperationStateViewModel State { get; }

    public RemoteViewModel Remote { get; }

    public HistoryViewModel History { get; }

    public CompareViewModel Compare { get; }

    public FileHistoryViewModel FileHistory { get; }

    public BlameViewModel Blame { get; }

    public MergeViewModel Merge { get; }

    public RebaseViewModel Rebase { get; }

    public RebasePlanViewModel EditCommits { get; }

    public CherryPickViewModel CherryPick { get; }

    public RevertViewModel Revert { get; }

    public ResetViewModel Reset { get; }

    public OperationBarViewModel Operation { get; }

    public ConflictActionsViewModel ConflictActions { get; }

    public ConflictEditorHost ConflictEditor { get; }

    public SwitchStashViewModel SwitchStash { get; }

    public BranchActionsViewModel BranchActions { get; }

    public BranchDeleteViewModel BranchDelete { get; }

    public BranchRenameViewModel BranchRename { get; }

    public BranchUpstreamViewModel BranchUpstream { get; }

    public BranchCreateAtViewModel BranchCreateAt { get; }

    public RemoteBranchDeleteViewModel RemoteBranchDelete { get; }

    public BranchesViewModel Branches { get; }

    public RepositoryBarViewModel Bar { get; }

    public RepositoryPickerViewModel Picker { get; }

    public RepositoryGroupsViewModel Groups { get; }

    public RepositoryMenuListsViewModel MenuLists { get; }

    public RepositoryCreateViewModel Create { get; }

    public SidebarListsViewModel SidebarLists { get; }

    public WorktreeListViewModel Worktrees { get; }

    public WorktreeActionsViewModel WorktreeActions { get; }

    public WorktreeAddViewModel WorktreeAdd { get; }

    public StashesViewModel Stashes { get; }

    public StashActionsViewModel StashActions { get; }

    public BranchFilterViewModel BranchFilter { get; }

    public DiscardViewModel Discard { get; }

    public ChangesViewModel Changes { get; }

    public DiffViewModel Diff { get; }

    public CommitViewModel Commit { get; }

    public ThemeViewModel Theme { get; }

    public WorkspaceViewModel Workspace { get; }

    public CommandPaletteViewModel Palette { get; }

    public ToolbarViewModel Toolbar { get; }

    public SidebarViewModel Sidebar { get; }

    public RepositoryListViewModel Repositories { get; }

    public OverlayViewModel Overlay { get; }

    public IdentityChipViewModel Identity { get; }

    /// <summary>Settings → Identities.</summary>
    public IdentitiesViewModel Identities { get; }

    public StatusBarViewModel StatusBar { get; }

    public MainWindowViewModel Shell { get; }

    /// <summary>Waits for fire-and-forget view model work (diff loads, debounced saves) to settle.</summary>
    public static async Task UntilAsync(Func<bool> condition, int timeoutMilliseconds = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition was not met in time.");
            }

            await Task.Delay(10);
        }
    }
}
