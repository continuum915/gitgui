using System.Collections.ObjectModel;
using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The branch picker: local branches, then remote-tracking branches (read-only). It loads when opened and
/// reloads while open whenever the repository snapshot changes, so it never shows a stale list.
/// </summary>
public sealed class BranchesViewModel : ViewModelBase
{
    private readonly IBranchWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private CancellationTokenSource? _loading;
    private BranchScope? _loadedScope;
    private bool _isOpen;
    private string? _message;

    public BranchesViewModel(IBranchWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, BranchActionsViewModel actions, BranchEditDialogs edit)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        Actions = actions;
        Actions.Completed += OnActionCompleted;
        Edit = edit;
        Edit.Delete.Deleted += OnEdited;
        Edit.Rename.Renamed += OnEdited;
        Edit.Upstream.Changed += OnEdited;
        Edit.CreateAt.Created += OnEdited;
        Edit.RemoteDelete.Deleted += OnEdited;
        OpenCommand = new AsyncActionCommand(_ => { IsOpen = true; return Task.CompletedTask; }, state.Report);
        _sessions.SnapshotChanged += OnSnapshotChanged;
    }

    /// <summary>The branch reads, shared with the sidebar's lists.</summary>
    public IBranchWorkflow Workflow => _workflow;

    public ObservableCollection<BranchRowViewModel> Local { get; } = new();

    public ObservableCollection<BranchRowViewModel> Remote { get; } = new();

    public BranchActionsViewModel Actions { get; }

    /// <summary>Rename, upstream, delete, create-at and delete on the remote for the row menus (sidebar and History) and the palette.</summary>
    public BranchEditDialogs Edit { get; }

    /// <summary>The delete flow, kept here so the picker and sidebar bindings stay as they were.</summary>
    public BranchDeleteViewModel Delete => Edit.Delete;

    public AsyncActionCommand OpenCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (SetField(ref _isOpen, value) && value)
            {
                Start(EnsureLoadedAsync);
            }
        }
    }

    public bool HasRemote => Remote.Count > 0;

    public string? Message
    {
        get => _message;
        private set => SetField(ref _message, value);
    }

    public string? Note => _sessions.Current?.Status.Branch.IsDetached == true
        ? "HEAD is detached: no branch is checked out."
        : null;

    /// <summary>Loads when never loaded, or when the repository changed since the last load.</summary>
    public async Task EnsureLoadedAsync()
    {
        var scope = _workflow.CurrentScope;
        if (scope is null)
        {
            Reset();
            Message = "Open a repository to see its branches.";
            return;
        }

        if (scope == _loadedScope)
        {
            return;
        }

        _loading?.Cancel();
        _loading?.Dispose();
        var source = _loading = new CancellationTokenSource();
        try
        {
            var result = await _workflow.LoadAsync(scope, source.Token);
            if (!source.IsCancellationRequested && !IsDisposed)
            {
                Apply(scope, result);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer load; that load owns the list now.
        }
    }

    private void Apply(BranchScope scope, BranchesResult result)
    {
        switch (result.Status)
        {
            case BranchesStatus.Loaded:
                Reset();
                _loadedScope = scope;
                Fill(result.Branches!);
                break;
            case BranchesStatus.Failed:
                Message = $"Could not load branches: {result.Message}";
                break;
            default:
                // The repository moved on; the snapshot change that caused this reloads the list.
                _loadedScope = null;
                break;
        }
    }

    private void Fill(IReadOnlyList<GitBranch> branches)
    {
        foreach (var branch in branches)
        {
            (branch.IsRemote ? Remote : Local).Add(new BranchRowViewModel(branch) { Target = branch.IsRemote ? RemoteCheckoutTarget.For(branch, branches) : null });
        }

        Message = Local.Count == 0 && Remote.Count == 0 ? "No branches yet. Make a first commit to create one." : null;
        Raise(nameof(HasRemote));
    }

    private void Reset()
    {
        _loadedScope = null;
        Local.Clear();
        Remote.Clear();
        Message = null;
        Raise(nameof(HasRemote));
        Raise(nameof(Note));
    }

    // A create without a switch (here or at a History commit), a delete, a rename or an upstream change of another branch does not change the status snapshot, so the list must be invalidated by hand.
    private void OnActionCompleted(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            _loadedScope = null;
            IsOpen = false;
        });

    private void OnEdited(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            _loadedScope = null;
            Start(EnsureLoadedAsync);
        });

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() =>
        {
            Raise(nameof(Note));
            if (_isOpen)
            {
                Start(EnsureLoadedAsync);
            }
        });

    private void Start(Func<Task> work) => Background.Run(work, _state.Report);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        Actions.Completed -= OnActionCompleted;
        Edit.Delete.Deleted -= OnEdited;
        Edit.Rename.Renamed -= OnEdited;
        Edit.Upstream.Changed -= OnEdited;
        Edit.CreateAt.Created -= OnEdited;
        Edit.RemoteDelete.Deleted -= OnEdited;
        _loading?.Cancel();
        _loading?.Dispose();
        Actions.Dispose();
        Edit.Delete.Dispose();
        Edit.Rename.Dispose();
        Edit.Upstream.Dispose();
        Edit.CreateAt.Dispose();
        Edit.RemoteDelete.Dispose();
    }
}
