using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.FileHistory;
using GitGui.Application.History;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>A finished read of the File tab's list: the scope it was read in, what was asked, and the result.</summary>
public sealed record FileHistoryLoaded(HistoryScope Scope, FileHistoryRequest Request, HistoryResult<FileHistoryRead> Result);

/// <summary>
/// The File tab's reads: the open file is read when opened, when HEAD moves or the working
/// file changes (a list from HEAD), on F5 and on focus; a list from a fixed commit reads once. The latest read wins,
/// Cancel stops it, and Load more reads again with twice the count. Opening another repository closes the file.
/// </summary>
public sealed class FileHistoryReader : ViewModelBase
{
    /// <summary>The first read lists this many commits; Load more doubles it (Git's --skip is wrong with --follow).</summary>
    public const int FirstTake = 1000;

    private readonly IFileHistoryWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly RepositoryBarViewModel _repository;
    private CancellationTokenSource? _reading;
    private FileHistoryRequest? _request;
    private Guid? _session;
    private int _take = FirstTake;
    private bool _hasMore;
    private bool _isLoading;

    public FileHistoryReader(IFileHistoryWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, RepositoryBarViewModel repository)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _repository = repository;
        LoadMoreCommand = new RelayCommand(LoadMore, () => _hasMore && !_isLoading);
        CancelCommand = new RelayCommand(Cancel);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _repository.Refreshed += OnRefreshed;
    }

    /// <summary>Raised on the UI context with each read that finished for the open file.</summary>
    public event EventHandler<FileHistoryLoaded>? Loaded;

    /// <summary>Raised when another repository was opened, which closes the file.</summary>
    public event EventHandler? Closed;

    public IRelayCommand LoadMoreCommand { get; }

    public IRelayCommand CancelCommand { get; }

    /// <summary>The open file and where its list starts, or null when none is open.</summary>
    public FileHistoryRequest? Request => _request;

    /// <summary>The workflow for the File tab's other reads (blame), sharing this reader's scope rules.</summary>
    public IFileHistoryWorkflow Workflow => _workflow;

    /// <summary>The checked-out branch for "on main", or null when HEAD is detached or no repository is open.</summary>
    public string? Branch => _sessions.Current?.Status.Branch is { IsDetached: false } branch ? branch.Head : null;

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            SetField(ref _isLoading, value);
            LoadMoreCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Starts reading <paramref name="request"/>'s file from the first count, replacing any other.</summary>
    public void Open(FileHistoryRequest request)
    {
        _request = request;
        _session = _workflow.CurrentScope?.SessionId;
        _take = FirstTake;
        SetHasMore(false);
        Start();
    }

    public void Close()
    {
        _reading?.Cancel();
        _request = null;
        IsLoading = false;
    }

    /// <summary>Whether the last read had more commits than it listed (Load more is offered).</summary>
    public void SetHasMore(bool hasMore)
    {
        _hasMore = hasMore;
        LoadMoreCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Reads the open file's history. A newer call cancels this one.</summary>
    public async Task RefreshAsync()
    {
        if (_request is not { } request || _workflow.CurrentScope is not { } scope)
        {
            return;
        }

        _reading?.Cancel();
        _reading?.Dispose();
        var source = _reading = new CancellationTokenSource();
        IsLoading = true;
        try
        {
            var read = await _workflow.LoadAsync(new FileLogRequest(scope, request.Start, request.Path, _take), source.Token);
            if (!source.IsCancellationRequested && !IsDisposed && ReferenceEquals(_request, request) && read.Status != HistoryStatus.Obsolete)
            {
                Loaded?.Invoke(this, new FileHistoryLoaded(scope, request, read));
            }
        }
        finally
        {
            if (ReferenceEquals(_reading, source))
            {
                IsLoading = false;
            }
        }
    }

    private void LoadMore()
    {
        _take *= 2;
        Start();
    }

    private void Cancel()
    {
        _reading?.Cancel();
        IsLoading = false;
    }

    private void Start() => Background.Run(RefreshAsync, _state.Report);

    // Another repository closes the file; a list from HEAD follows HEAD and the working file (a fixed start reads once).
    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() =>
        {
            if (_request is null)
            {
                return;
            }

            if (snapshot?.Session.Id != _session)
            {
                Close();
                Closed?.Invoke(this, EventArgs.Empty);
            }
            else if (_request.Start.IsHead)
            {
                Start();
            }
        });

    private void OnRefreshed(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            if (_request is { Start.IsHead: true })
            {
                Start();
            }
        });

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _repository.Refreshed -= OnRefreshed;
        _reading?.Cancel();
        _reading?.Dispose();
    }
}
