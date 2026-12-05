using GitGui.App.ViewModels;
using GitGui.Application.Branches;
using GitGui.Application.Changes;
using GitGui.Application.History;
using GitGui.Application.Hosting;
using GitGui.Application.Identity;
using GitGui.Application.Commit;
using GitGui.Application.CommitActions;
using GitGui.Application.Compare;
using GitGui.Application.Diff;
using GitGui.Application.FileHistory;
using GitGui.Application.Logging;
using GitGui.Application.Merge;
using GitGui.Application.Rebase;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Application.Stashes;
using GitGui.Application.Tags;
using GitGui.Application.Worktrees;
using GitGui.Infrastructure.Git;
using GitGui.Infrastructure.Hosting;
using GitGui.Infrastructure.Platform;

namespace GitGui.App;

/// <summary>The only place that constructs adapters and application services. Not a service locator.</summary>
internal static class CompositionRoot
{
    public static MainWindowViewModel CreateMainWindowViewModel()
    {
        var log = new FileAppLog();
        var runner = new GitProcessRunner();
        var locator = new GitRepositoryLocator(runner);

        var coordinator = new OperationCoordinator();
        var installation = new GitInstallationService(runner);
        var sessions = new RepositorySessionService(
            coordinator,
            installation,
            locator,
            new GitRepositoryStatusService(runner, new GitStatusParser()),
            log);

        var preferences = new RepositoryPreferencesService(new JsonAppStateStore(), locator);
        var mutations = new MutationRunner(coordinator, sessions, log);

        var state = new OperationStateViewModel(coordinator, log);
        var overlay = new OverlayViewModel(state);
        var open = new RepositoryOpenWorkflow(sessions, preferences);
        var identities = Identities(runner, open, preferences, installation);
        var repository = new RepositoryBarViewModel(open, sessions, state, Folder(sessions, state, preferences));
        var branches = Branches(runner, mutations, preferences, (sessions, state, overlay));
        // Settings → Diffs → Ignore whitespace, read by every service that reads diffs for display (never by hunk staging).
        var shown = new DiffWhitespace();
        var stashes = Stashes(runner, sessions, mutations, state, overlay, shown);
        var worktrees = Worktrees(new GitWorktreeService(runner), mutations, open, branches, (sessions, state, overlay, repository));
        var remote = Remote(runner, mutations, coordinator, (sessions, state, overlay));
        var lists = new RepositoryMenuListsViewModel(repository, worktrees, state, new RepositoryGroupsViewModel(new RepositoryGroupsWorkflow(open, preferences, locator), repository, state, overlay, worktrees));
        var workspace = Workspace(runner, mutations, preferences, (stashes.Reads, repository, shown), (sessions, state, overlay));

        return new MainWindowViewModel(
            new ToolbarViewModel(Picker(runner, (coordinator, installation, open, identities.Remote), lists, (repository, overlay, state)), new BranchFilterViewModel(branches, repository, state), remote, new ThemeViewModel(preferences, state), new CommandPaletteViewModel(new PaletteRecentsViewModel(preferences, state), state.Report)),
            new SidebarViewModel(repository, workspace, new SidebarListsViewModel(sessions, state, branches, repository, new SidebarSections(stashes.List, worktrees, new TagListViewModel(new TagWorkflow(sessions, new GitTagService(runner)), sessions, state))), preferences, state),
            workspace,
            overlay,
            new StatusBarViewModel(sessions, state, remote, new OperationProgressViewModel(coordinator, state, overlay),
                Identity(identities, (mutations, coordinator), (sessions, state, overlay))));
    }

    // The repository menu: recents, groups and worktrees (lists), and Clone (with Browse) / New repository.
    private static RepositoryPickerViewModel Picker(
        GitProcessRunner runner,
        (OperationCoordinator Coordinator, GitInstallationService Installation, RepositoryOpenWorkflow Open, RemoteRepositoryWorkflow Remote) app,
        RepositoryMenuListsViewModel lists,
        (RepositoryBarViewModel Repository, OverlayViewModel Overlay, OperationStateViewModel State) ui)
    {
        var (repository, overlay, state) = ui;
        var create = new RepositoryCreateWorkflow(app.Coordinator, new GitRepositoryCreateService(runner), app.Installation, app.Open);
        return new RepositoryPickerViewModel(repository, overlay, state, new RepositoryCreateViewModel(create, app.Remote, repository, overlay, state), lists);
    }

    // One identity reader and one list of saved identities, shared by the identity chip and the Clone dialog's Browse,
    // which lists the saved GitHub accounts' repositories.
    private static (GitIdentityService Reader, SavedIdentitiesWorkflow Saved, RemoteRepositoryWorkflow Remote) Identities(
        GitProcessRunner runner, RepositoryOpenWorkflow open, RepositoryPreferencesService preferences, GitInstallationService installation)
    {
        var identity = new GitIdentityService(runner, new StoredLoginReader());
        var saved = new SavedIdentitiesWorkflow(open, preferences, identity, new SshConfigReader(), installation);
        return (identity, saved, new RemoteRepositoryWorkflow(saved, identity, installation, new GitCredentialStore(runner), new GitHubRepositoryApi()));
    }

    // Repository identity: the status bar chip and Settings → Identities.
    private static IdentityChipViewModel Identity(
        (GitIdentityService Reader, SavedIdentitiesWorkflow Saved, RemoteRepositoryWorkflow Remote) identities,
        (MutationRunner Mutations, OperationCoordinator Coordinator) app,
        (RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay) shared)
    {
        var (sessions, state, overlay) = shared;
        var (identity, saved, _) = identities;
        return new IdentityChipViewModel(new IdentityWorkflow(sessions, identity, app.Mutations, app.Coordinator), sessions, state, overlay, new IdentitiesViewModel(saved, state));
    }

    private static RemoteViewModel Remote(
        GitProcessRunner runner,
        MutationRunner mutations,
        OperationCoordinator coordinator,
        (RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay) shared)
    {
        var (sessions, state, overlay) = shared;
        var remotes = new GitRemoteService(runner);
        var fetch = new FetchWorkflow(mutations, remotes);
        var forcePush = new ForcePushViewModel(new ForcePushWorkflow(mutations, sessions, remotes), fetch, sessions, state, overlay);
        var lockFile = new LockFileViewModel(new LockFileWorkflow(mutations, sessions, coordinator, new GitLockFileService(runner)), sessions, state, overlay);
        return new RemoteViewModel(new RemoteWorkflows(fetch, new PullWorkflow(mutations, remotes), new PushWorkflow(mutations, remotes)), sessions, state, forcePush, lockFile);
    }

    private static BranchesViewModel Branches(
        GitProcessRunner runner,
        MutationRunner mutations,
        RepositoryPreferencesService preferences,
        (RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay) shared)
    {
        var (sessions, state, overlay) = shared;
        var reader = new GitBranchService(runner);
        var writer = new GitBranchChangeService(runner);
        var changes = new BranchChangeWorkflow(mutations, reader, writer);
        var edit = EditDialogs(runner, mutations, shared);
        var merge = new MergeViewModel(new MergeWorkflow(mutations, sessions, new GitMergeService(runner), reader), sessions, state, overlay, preferences);
        var rebase = new RebaseViewModel(new RebaseWorkflow(mutations, sessions, new GitRebaseService(runner), reader), sessions, state, overlay);
        var editCommits = new RebasePlanViewModel(new InteractiveRebaseWorkflow(mutations, sessions, new GitInteractiveRebaseService(runner), new GitHistoryService(runner)), sessions, state, overlay);
        var pick = new CherryPickViewModel(new CherryPickWorkflow(mutations, sessions, new GitCommitActionService(runner), reader), sessions, state, overlay, preferences);
        return new(new BranchWorkflow(sessions, reader), sessions, state, new BranchActionsViewModel(changes, sessions, state, overlay, new BranchDialogs(merge, rebase, editCommits, pick)), edit);
    }

    // The row menus' and the palette's branch dialogs: rename, upstream, delete, create at a commit, delete on the remote.
    private static BranchEditDialogs EditDialogs(
        GitProcessRunner runner,
        MutationRunner mutations,
        (RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay) shared)
    {
        var (sessions, state, overlay) = shared;
        var reader = new GitBranchService(runner);
        var writer = new GitBranchChangeService(runner);
        var remotes = new GitRemoteService(runner);
        var edits = new BranchEditWorkflow(mutations, reader, writer);
        var upstream = new BranchUpstreamViewModel(edits, sessions, state, overlay);
        var createAt = new BranchCreateAtViewModel(new BranchCreateAtWorkflow(mutations, reader, writer, remotes), edits, sessions, state, overlay);
        var remoteDelete = new RemoteBranchDeleteViewModel(new RemoteBranchDeleteWorkflow(mutations, reader, remotes), sessions, state, overlay, upstream);
        return new BranchEditDialogs(new BranchRenameViewModel(edits, sessions, state, overlay), upstream, new BranchDeleteViewModel(new BranchDeleteWorkflow(mutations, reader, writer), sessions, state, overlay), createAt, remoteDelete);
    }

    private static WorkspaceViewModel Workspace(
        GitProcessRunner runner,
        MutationRunner mutations,
        RepositoryPreferencesService preferences,
        (StashWorkflow StashReads, RepositoryBarViewModel Repository, DiffWhitespace Shown) reads,
        (RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay) shared)
    {
        var (sessions, state, overlay) = shared;
        var (stashReads, repository, shown) = reads;
        var whitespace = new DiffWhitespaceViewModel(preferences, state, shown);
        var history = new HistoryWorkflow(sessions, new GitHistoryService(runner, shown));
        var compare = new CompareWorkflow(sessions, new GitCompareService(runner, shown), new GitWorktreeService(runner), new GitBranchService(runner));
        var files = new FileHistoryWorkflow(sessions, new GitFileHistoryService(runner), new GitBlameService(runner), new GitHistoryService(runner, shown), new GitDiffService(runner, shown));
        var file = new FileHistoryViewModel(new FileHistoryReader(files, sessions, state, repository));
        return new WorkspaceViewModel(
            Changes(runner, mutations, preferences, shared),
            Composer(new CommitWorkflow(mutations, new GitCommitService(runner), new GitMergeService(runner)), sessions, state, overlay),
            new WorkspaceModes(
                new HistoryViewModel(history, sessions, state, new CommitDetailsViewModel(history)),
                new CompareViewModel(compare, sessions, state, repository, new CompareSidesViewModel(compare)),
                CommitActions(runner, mutations, shared),
                file,
                new BlameViewModel(file, new FileViewOptionsViewModel(preferences, state, whitespace), state)),
            Diff(runner, mutations, preferences, new DiffSources(new RepositoryDiffWorkflow(sessions, new GitDiffService(runner, shown)), history, stashReads, compare, files), (shared, whitespace)),
            new PaneLayoutViewModel(preferences, state));
    }

    // The diff pane: its layout, hunk staging (always from the full diff) and the Ignore whitespace option it shares with blame.
    private static DiffViewModel Diff(
        GitProcessRunner runner,
        MutationRunner mutations,
        RepositoryPreferencesService preferences,
        DiffSources sources,
        ((RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay) Shared, DiffWhitespaceViewModel Whitespace) context)
    {
        var ((sessions, state, overlay), whitespace) = context;
        return new DiffViewModel(
            sources,
            new DiffLayoutViewModel(preferences, state),
            new HunkActionsViewModel(new HunkWorkflow(mutations, new GitHunkService(runner), new GitDiscardService(runner)), sessions, state, overlay),
            whitespace);
    }

    // History's Revert… and Reset….
    private static CommitActionDialogs CommitActions(
        GitProcessRunner runner,
        MutationRunner mutations,
        (RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay) shared)
    {
        var (sessions, state, overlay) = shared;
        var actions = new GitCommitActionService(runner);
        return new CommitActionDialogs(
            new RevertViewModel(new RevertWorkflow(mutations, sessions, actions, new GitHistoryService(runner)), sessions, state, overlay),
            new ResetViewModel(new ResetWorkflow(mutations, sessions, actions, new GitBranchService(runner)), sessions, state, overlay));
    }

    private static ChangesViewModel Changes(
        GitProcessRunner runner,
        MutationRunner mutations,
        RepositoryPreferencesService preferences,
        (RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay) shared)
    {
        var (sessions, state, overlay) = shared;
        var index = new GitIndexService(runner);
        var discard = new DiscardViewModel(new DiscardWorkflow(mutations, new GitDiscardService(runner)), sessions, state, overlay);
        var conflicts = new ConflictEditorWorkflow(mutations, sessions, new GitConflictService(runner), index);
        var editor = new ConflictEditorHost(conflicts, sessions, state, overlay, new ConflictLayoutViewModel(preferences, state));
        var actions = new ChangeActions(
            discard,
            new OperationBarViewModel(new AbortWorkflow(mutations, new GitMergeService(runner)), sessions, state, overlay, new OperationBarParts(
                new OperationStepsViewModel(new ContinueWorkflow(mutations, new GitRebaseService(runner)), sessions, state, overlay),
                new ConflictAllFilesViewModel(conflicts, editor, sessions, state, overlay),
                discard)),
            new ConflictActionsViewModel(new ConflictWorkflow(mutations, sessions, index), sessions, state, overlay),
            editor,
            new ChangeListOptionsViewModel(preferences, state));
        return new ChangesViewModel(sessions, new RepositoryChangesWorkflow(mutations, index), state, actions);
    }

    private static CommitViewModel Composer(CommitWorkflow commits, RepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay) =>
        new(commits, new CommitDraftService(new JsonCommitDraftStore()), sessions, state, new AmendViewModel(commits, sessions, state, overlay));

    private static WorktreeListViewModel Worktrees(
        GitWorktreeService service,
        MutationRunner mutations,
        RepositoryOpenWorkflow open,
        BranchesViewModel branches,
        (RepositorySessionService Sessions, OperationStateViewModel State, OverlayViewModel Overlay, RepositoryBarViewModel Repository) shared)
    {
        var changes = new WorktreeChangeWorkflow(mutations, service, open, shared.Sessions, new GitRepositoryCreateService(new GitProcessRunner()));
        var add = new WorktreeAddViewModel(changes, shared.Sessions, branches, shared.State, shared.Overlay);
        var actions = new WorktreeActionsViewModel(changes, shared.Sessions, shared.State, shared.Overlay, add);
        return new(new WorktreeWorkflow(shared.Sessions, service), shared.Sessions, shared.State, shared.Repository, actions);
    }

    // Open in Explorer and Open in Terminal, with the terminal chosen in Settings.
    private static RepositoryFolderViewModel Folder(RepositorySessionService sessions, OperationStateViewModel state, RepositoryPreferencesService preferences)
    {
        var folder = new RepositoryFolderWorkflow(sessions, new SystemFileExplorer(), new SystemTerminalLauncher());
        return new RepositoryFolderViewModel(folder, sessions, state, new TerminalChoiceViewModel(preferences, state, folder));
    }

    // The reads also feed the diff pane, for the stash detail's files.
    private static (StashWorkflow Reads, StashesViewModel List) Stashes(GitProcessRunner runner, RepositorySessionService sessions, MutationRunner mutations, OperationStateViewModel state, OverlayViewModel overlay, DiffWhitespace shown)
    {
        var reader = new GitStashService(runner);
        var reads = new StashWorkflow(sessions, reader, new GitHistoryService(runner, shown));
        var changes = new StashChangeWorkflow(mutations, reader, new GitStashChangeService(runner));
        return (reads, new(reads, sessions, state, new StashActionsViewModel(changes, sessions, state, overlay)));
    }
}
