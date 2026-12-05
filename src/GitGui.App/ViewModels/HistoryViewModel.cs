using GitGui.App.Commands;
using GitGui.Application.History;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The History view: a paged list of the current branch's commits. Read-only. It reloads when the
/// repository or its HEAD changes and shows the commit and file selection through the shared diff pane.
/// </summary>
public sealed class HistoryViewModel : ViewModelBase
{
    public const int PageSize = 200;

    private readonly IHistoryWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private CancellationTokenSource? _loading;
    private HistoryScope? _loadedScope;
    private HistoryQuery? _loadedQuery;
    private CommitRowViewModel? _selected;
    private bool _isActive;
    private bool _hasMore;
    private bool _isLoading;
    private string? _message;

    public HistoryViewModel(
        IHistoryWorkflow workflow,
        IRepositorySessionService sessions,
        OperationStateViewModel state,
        CommitDetailsViewModel details)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        Details = details;
        Reveal = new HistoryReveal(this, sessions, state);
        Filter.Changed += OnFilterChanged;
        LoadMoreCommand = new AsyncActionCommand(_ => LoadMoreAsync(), state.Report, _ => _hasMore && !_isLoading);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        Details.FileSelected += OnFileSelected;
    }

    /// <summary>Raised when the diff pane should switch source: a file was chosen, or the view was shown or hidden.</summary>
    public event EventHandler<CommitFileSelection?>? DiffSourceChanged;

    /// <summary>Raised after a page of commits was added to <see cref="Commits"/>.</summary>
    public event EventHandler? PageLoaded;

    public CommitRowList Commits { get; } = new();

    public CommitDetailsViewModel Details { get; }

    /// <summary>The filter box above the list (Ctrl+F).</summary>
    public HistoryFilterViewModel Filter { get; } = new();

    /// <summary>Open in History from the File tab: pages until a commit is listed, then selects it.</summary>
    public HistoryReveal Reveal { get; }

    public AsyncActionCommand LoadMoreCommand { get; }

    /// <summary>The rows' edit actions (interactive rebase); set once by <see cref="FollowUps"/>, since the editor lives with the branch actions.</summary>
    public HistoryEditActions? EditActions { get; set; }

    /// <summary>The rows' Revert… and Reset… (commit actions); set once by <see cref="FollowUps"/>.</summary>
    public HistoryCommitActions? CommitActions { get; set; }

    /// <summary>The rows' Create branch here… (branch management); set once by <see cref="FollowUps"/>.</summary>
    public HistoryBranchActions? BranchActions { get; set; }

    /// <summary>The rows' Create tag…; set once by the shell, which owns the tag list.</summary>
    public HistoryTagActions? TagActions { get; set; }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (!SetField(ref _isActive, value))
            {
                return;
            }

            DiffSourceChanged?.Invoke(this, value ? Details.Current : null);
            if (value)
            {
                Start(EnsureLoadedAsync);
            }
        }
    }

    public bool HasMore
    {
        get => _hasMore;
        private set
        {
            SetField(ref _hasMore, value);
            LoadMoreCommand.RaiseCanExecuteChanged();
        }
    }

    public string? Message
    {
        get => _message;
        private set => SetField(ref _message, value);
    }

    public string? Note => _sessions.Current?.Status.Branch.IsDetached == true
        ? "HEAD is detached: showing history from the checked-out commit."
        : null;

    public CommitRowViewModel? SelectedCommit
    {
        get => _selected;
        set
        {
            if (!SetField(ref _selected, value))
            {
                return;
            }

            if (value is not null && _loadedScope is { } scope)
            {
                Start(() => Details.ShowAsync(scope, value.Summary));
            }
            else
            {
                Details.Clear();
            }
        }
    }

    /// <summary>Loads the first page when the view has never loaded or the repository/HEAD moved since.</summary>
    public async Task EnsureLoadedAsync()
    {
        var scope = _workflow.CurrentScope;
        if (scope is null)
        {
            Reset();
            Message = "Open a repository to see its history.";
            return;
        }

        Filter.Follow(scope.SessionId);
        if (scope != _loadedScope || Filter.Query != _loadedQuery)
        {
            Reset();
            await LoadPageAsync(scope, Filter.Query, 0);
        }
    }

    private Task LoadMoreAsync() =>
        _loadedScope is { } scope && _loadedQuery is { } query ? LoadPageAsync(scope, query, Commits.Count) : Task.CompletedTask;

    private async Task LoadPageAsync(HistoryScope scope, HistoryQuery query, int skip)
    {
        _loading?.Cancel();
        _loading?.Dispose();
        var source = _loading = new CancellationTokenSource();
        SetLoading(true);

        try
        {
            var result = await _workflow.LoadPageAsync(new HistoryPageRequest(scope, skip, PageSize) { Query = query }, source.Token);
            if (source.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            Apply(scope, query, result);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer load; that load owns the list now.
        }
        finally
        {
            if (ReferenceEquals(_loading, source))
            {
                SetLoading(false);
            }
        }
    }

    private void Apply(HistoryScope scope, HistoryQuery query, HistoryResult<IReadOnlyList<GitCommitSummary>> result)
    {
        switch (result.Status)
        {
            case HistoryStatus.Loaded:
                (_loadedScope, _loadedQuery) = (scope, query);
                Commits.Append(result.Value!);
                HasMore = result.Value!.Count == PageSize;
                Message = Commits.Count == 0 && !query.Filters ? "No commits yet." : null;
                Filter.Listed(Commits.Count, HasMore);
                PageLoaded?.Invoke(this, EventArgs.Empty);
                break;
            case HistoryStatus.Failed:
                Message = $"Could not load history: {result.Message}";
                break;
            default:
                // The repository moved on; the snapshot change that caused this reloads the view.
                _loadedScope = null;
                break;
        }
    }

    private void Reset()
    {
        _loading?.Cancel();
        (_loadedScope, _loadedQuery) = (null, null);
        SelectedCommit = null;
        Commits.Clear();
        HasMore = false;
        Message = null;
        Raise(nameof(Note));
    }

    private void SetLoading(bool value)
    {
        _isLoading = value;
        LoadMoreCommand.RaiseCanExecuteChanged();
    }

    private void OnFileSelected(object? sender, CommitFileSelection? selection)
    {
        if (_isActive)
        {
            DiffSourceChanged?.Invoke(this, selection);
        }
    }

    private void OnFilterChanged(object? sender, EventArgs e) => RunOnUiContext(() => Start(EnsureLoadedAsync));

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() =>
        {
            Raise(nameof(Note));
            if (_isActive)
            {
                Start(EnsureLoadedAsync);
            }
        });

    private void Start(Func<Task> work) => Background.Run(work, _state.Report);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        Details.FileSelected -= OnFileSelected;
        Filter.Changed -= OnFilterChanged;
        Filter.Dispose();
        _loading?.Cancel();
        _loading?.Dispose();
        Details.Dispose();
    }
}
