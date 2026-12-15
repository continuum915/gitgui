using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Sessions;
using GitGui.Application.Worktrees;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Every worktree of the open clone, from Git, for the sidebar and the repository menu. It
/// reloads with the snapshot and after worktree writes, then reads in the background each branch's distance from the base
/// (one call) and each worktree's uncommitted-file count.
/// </summary>
public sealed class WorktreeListViewModel : ViewModelBase
{
    private readonly IWorktreeWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly RepositoryBarViewModel _repository;
    private CancellationTokenSource? _loading;
    private BranchScope? _loadedScope;
    private IReadOnlyList<WorktreeRow> _rows = [];

    public WorktreeListViewModel(IWorktreeWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, RepositoryBarViewModel repository, WorktreeActionsViewModel actions)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _repository = repository;
        Actions = actions;
        OpenCommand = new AsyncActionCommand(row => OpenAsync(row as WorktreeRow), state.Report);
        CleanUpCommand = new AsyncActionCommand(_ => Actions.PruneCommand.ExecuteAsync(Missing), state.Report);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        Actions.Completed += OnChanged;
    }

    public WorktreeActionsViewModel Actions { get; }

    /// <summary>Parameter: a <see cref="WorktreeRow"/>. Opens it in this window; a missing one offers clean up.</summary>
    public AsyncActionCommand OpenCommand { get; }

    /// <summary>"Clean up (N)": forgets the worktrees whose folder is gone, after a confirmation.</summary>
    public AsyncActionCommand CleanUpCommand { get; }

    /// <summary>All worktrees, main first, then by folder name.</summary>
    public IReadOnlyList<WorktreeRow> Rows
    {
        get => _rows;
        private set
        {
            SetField(ref _rows, value);
            foreach (var name in new[] { nameof(Others), nameof(Count), nameof(Open), nameof(Missing), nameof(HasMissing), nameof(CleanUpLabel), nameof(CloneName) })
            {
                Raise(name);
            }
        }
    }

    /// <summary>The rows below the open worktree's own row in the sidebar.</summary>
    public IReadOnlyList<WorktreeRow> Others => _rows.Where(row => !row.IsOpen).ToArray();

    public WorktreeRow? Open => _rows.FirstOrDefault(row => row.IsOpen);

    public int Count => _rows.Count == 0 && _sessions.Current is not null ? 1 : _rows.Count;

    public IReadOnlyList<WorktreeRow> Missing => _rows.Where(row => row.IsMissing).ToArray();

    public bool HasMissing => _rows.Any(row => row.IsMissing);

    public string CleanUpLabel => $"Clean up ({Missing.Count})";

    /// <summary>The clone's name: the main worktree's folder.</summary>
    public string CloneName => _rows.FirstOrDefault(row => row.IsMain)?.Worktree.FolderName ?? _repository.RepositoryName;

    public async Task EnsureLoadedAsync()
    {
        var scope = _workflow.CurrentScope;
        if (scope is null)
        {
            _loadedScope = null;
            Rows = [];
            return;
        }

        if (scope == _loadedScope)
        {
            return;
        }

        _loading?.Cancel();
        _loading?.Dispose();
        var source = _loading = new CancellationTokenSource();
        var result = await _workflow.LoadAsync(scope, source.Token);
        if (source.IsCancellationRequested || IsDisposed || result.Status != BranchesStatus.Loaded)
        {
            return;
        }

        _loadedScope = scope;
        var open = _sessions.Current?.Session.Root;
        var main = result.Worktrees!.FirstOrDefault(worktree => worktree.IsMain)?.Path;
        Actions.Add.MainRoot = main;
        Rows = result.Worktrees!
            .Select(worktree => new WorktreeRow(worktree, main, WorktreePaths.Same(worktree.Path, open)))
            .OrderByDescending(row => row.IsMain)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var rows = _rows;
        await ReadBaseAsync(result.Worktrees!, rows, source.Token);
        await CountChangesAsync(rows, source.Token);
    }

    // Every refresh bumps the snapshot revision and reloads the list, so a fetch that moves the base reaches the rows.
    private async Task ReadBaseAsync(IReadOnlyList<GitWorktree> worktrees, IReadOnlyList<WorktreeRow> rows, CancellationToken token)
    {
        var distances = await _workflow.BaseDistancesAsync(worktrees, token);
        if (!token.IsCancellationRequested)
        {
            RunOnUiContext(() =>
            {
                foreach (var row in rows)
                {
                    row.SetBase(distances);
                }
            });
        }
    }

    // One status read per worktree, after the list is shown. The open worktree's count comes from its snapshot.
    private async Task CountChangesAsync(IReadOnlyList<WorktreeRow> rows, CancellationToken token)
    {
        foreach (var row in rows.Where(row => !row.IsOpen && !row.IsMissing).Take(WorktreeWorkflow.CountLimit))
        {
            var count = await _workflow.ChangeCountAsync(row.Path, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            RunOnUiContext(() => row.SetChanges(count));
        }
    }

    /// <summary>The main worktree of the clone <paramref name="path"/> belongs to, for grouping recents.</summary>
    public Task<string?> MainWorktreeOfAsync(string path) => _workflow.MainWorktreeOfAsync(path);

    /// <summary>Every worktree of the clone <paramref name="path"/> belongs to, for the repository list; null when Git cannot say.</summary>
    public Task<IReadOnlyList<GitWorktree>?> ListOfAsync(string path) => _workflow.ListOfAsync(path);

    private Task OpenAsync(WorktreeRow? row) => row switch
    {
        null or { IsOpen: true } => Task.CompletedTask,
        { IsMissing: true } => CleanUpCommand.ExecuteAsync(null),
        _ => _repository.OpenRecentCommand.ExecuteAsync(row.Path)
    };

    public void Reload()
    {
        _loadedScope = null;
        Background.Run(EnsureLoadedAsync, _state.Report);
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() => Background.Run(EnsureLoadedAsync, _state.Report));

    private void OnChanged(object? sender, EventArgs e) => RunOnUiContext(Reload);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        Actions.Completed -= OnChanged;
        _loading?.Cancel();
        _loading?.Dispose();
        Actions.Dispose();
    }
}
