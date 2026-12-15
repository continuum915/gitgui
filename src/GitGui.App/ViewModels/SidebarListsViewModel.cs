using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The sidebar's worktrees, local branches, remotes and stashes. Unlike the picker it stays loaded while the sidebar is
/// shown: it reloads when the repository snapshot changes and after a branch is created, switched or deleted.
/// Switching, deleting and checking out a remote branch reuse the picker's commands, so both places follow the same checks and dialogs.
/// </summary>
public sealed class SidebarListsViewModel : ViewModelBase
{
    private readonly IBranchWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly RepositoryBarViewModel _repository;
    private CancellationTokenSource? _loading;
    private BranchScope? _loadedScope;
    private IReadOnlyList<SidebarBranchRow> _branches = [];
    private IReadOnlyList<SidebarRemoteGroup> _remotes = [];
    private bool _isActive = true;

    public SidebarListsViewModel(IRepositorySessionService sessions, OperationStateViewModel state, BranchesViewModel picker, RepositoryBarViewModel repository, SidebarSections sections)
    {
        _workflow = picker.Workflow;
        Stashes = sections.Stashes;
        Worktrees = sections.Worktrees;
        Tags = sections.Tags;
        Repositories = sections.Repositories;
        _sessions = sessions;
        _state = state;
        _repository = repository;
        Picker = picker;
        ActivateBranchCommand = new AsyncActionCommand(row => ActivateAsync(row as SidebarBranchRow), state.Report);
        CheckOutRemoteCommand = new AsyncActionCommand(row => CheckOutRemoteAsync(row as SidebarRemoteBranch), state.Report);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        Picker.Actions.Completed += OnBranchesChanged;
        Picker.Delete.Deleted += OnBranchesChanged;
        Picker.Edit.Rename.Renamed += OnBranchesChanged;
        Picker.Edit.Upstream.Changed += OnBranchesChanged;
        Picker.Edit.CreateAt.Created += OnBranchesChanged;
        Picker.Edit.RemoteDelete.Deleted += OnBranchesChanged;
        Worktrees.Actions.Completed += OnBranchesChanged; // a new worktree may bring a new branch
    }

    public StashesViewModel Stashes { get; }

    /// <summary>The repository list at the window's left edge (owned here; shown beside the sidebar, not in it).</summary>
    public RepositoryListViewModel Repositories { get; }

    /// <summary>The repository's tags, newest first.</summary>
    public TagListViewModel Tags { get; }

    /// <summary>Every worktree of the clone, from Git.</summary>
    public WorktreeListViewModel Worktrees { get; }

    /// <summary>The branch picker, whose switch/delete/open commands the rows use.</summary>
    public BranchesViewModel Picker { get; }

    /// <summary>Parameter: a <see cref="SidebarBranchRow"/>. Opens the worktree holding it, switches to it, or (current) opens the picker.</summary>
    public AsyncActionCommand ActivateBranchCommand { get; }

    /// <summary>
    /// Parameter: a <see cref="SidebarRemoteBranch"/>. Creates the local branch that tracks it, or, when one already does,
    /// acts as clicking that local branch would (switch, open the worktree holding it, or for the current branch open the picker).
    /// </summary>
    public AsyncActionCommand CheckOutRemoteCommand { get; }


    public IReadOnlyList<SidebarBranchRow> Branches
    {
        get => _branches;
        private set => SetField(ref _branches, value);
    }


    public IReadOnlyList<SidebarRemoteGroup> Remotes
    {
        get => _remotes;
        private set
        {
            SetField(ref _remotes, value);
            Raise(nameof(HasRemotes));
        }
    }

    public bool HasRemotes => _remotes.Count > 0;

    /// <summary>"↑n" for the open worktree's commits to push, or empty.</summary>
    public string AheadText => _sessions.Current?.Status.Branch.AheadBy is > 0 and var ahead ? $"↑{ahead}" : string.Empty;

    /// <summary>Loads only while the sidebar is shown; showing it again catches up.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (!SetField(ref _isActive, value))
            {
                return;
            }

            Stashes.IsActive = value;
            Tags.IsActive = value;
            if (value)
            {
                Start(EnsureLoadedAsync);
            }
        }
    }

    public async Task EnsureLoadedAsync()
    {
        var scope = _workflow.CurrentScope;
        if (scope is null)
        {
            _loadedScope = null;
            Fill([]);
            return;
        }

        if (scope == _loadedScope || !_isActive)
        {
            return;
        }

        _loading?.Cancel();
        _loading?.Dispose();
        var source = _loading = new CancellationTokenSource();
        var result = await _workflow.LoadAsync(scope, source.Token);
        if (!source.IsCancellationRequested && !IsDisposed && result.Status == BranchesStatus.Loaded)
        {
            _loadedScope = scope;
            Fill(result.Branches!);
        }
    }

    private void Fill(IReadOnlyList<GitBranch> branches)
    {
        Branches = branches.Where(branch => !branch.IsRemote).Select(branch => new SidebarBranchRow(branch, _sessions.Current?.Session.Root) { Edit = Picker.Edit }).ToArray();
        var locals = branches.Where(branch => !branch.IsRemote).ToArray();
        var root = _sessions.Current?.Session.Root;
        Remotes = branches.Where(branch => branch is { IsRemote: true, Remote: not null })
            .GroupBy(branch => branch.Remote!, StringComparer.Ordinal)
            .Select(group => new SidebarRemoteGroup(group.Key, group.Select(branch => new SidebarRemoteBranch(RemoteCheckoutTarget.For(branch, locals), locals, root) { Edit = Picker.Edit }).ToArray()))
            .ToArray();
        Raise(nameof(AheadText));
    }

    private Task ActivateAsync(SidebarBranchRow? row) => row switch
    {
        null => Task.CompletedTask,
        { WorktreePath: { } path } => OpenAsync(path),
        { IsCurrent: true } => Picker.OpenCommand.ExecuteAsync(null),
        _ => Picker.Actions.SwitchCommand.ExecuteAsync(row.Row)
    };

    private Task CheckOutRemoteAsync(SidebarRemoteBranch? row) => row switch
    {
        null => Task.CompletedTask,
        { Tracking: { } local } => ActivateAsync(Branches.FirstOrDefault(branch => branch.Name == local.Name)),
        _ => Picker.Actions.CheckOutRemoteCommand.ExecuteAsync(row.Target)
    };

    private Task OpenAsync(string? path) => path is null ? Task.CompletedTask : _repository.OpenRecentCommand.ExecuteAsync(path);

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() =>
        {
            Raise(nameof(AheadText));
            Start(EnsureLoadedAsync);
        });

    // A created (not switched-to), deleted or renamed (not current) branch does not change the status snapshot, so reload by hand.
    private void OnBranchesChanged(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            _loadedScope = null;
            Start(EnsureLoadedAsync);
        });

    private void Start(Func<Task> work) => Background.Run(work, _state.Report);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        Picker.Actions.Completed -= OnBranchesChanged;
        Picker.Delete.Deleted -= OnBranchesChanged;
        Picker.Edit.Rename.Renamed -= OnBranchesChanged;
        Picker.Edit.Upstream.Changed -= OnBranchesChanged;
        Picker.Edit.CreateAt.Created -= OnBranchesChanged;
        Picker.Edit.RemoteDelete.Deleted -= OnBranchesChanged;
        Worktrees.Actions.Completed -= OnBranchesChanged;
        Repositories.Dispose();
        _loading?.Cancel();
        _loading?.Dispose();
        Stashes.Dispose();
        Worktrees.Dispose();
        Tags.Dispose();
    }
}

/// <summary>The sidebar sections with their own data and lifetimes, handed to <see cref="SidebarListsViewModel"/> together.</summary>
public sealed record SidebarSections(StashesViewModel Stashes, WorktreeListViewModel Worktrees, TagListViewModel Tags, RepositoryListViewModel Repositories);
