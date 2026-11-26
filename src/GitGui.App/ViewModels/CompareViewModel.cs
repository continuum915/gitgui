using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Compare;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The Compare mode's middle pane: reads the two sides when shown, when they change and when the repository is refreshed
/// (latest read wins, Cancel stops it), then shows the summary, the conflict line and the chosen view's files. The selected
/// file drives the shared diff while the mode is shown. Read-only.
/// </summary>
public sealed class CompareViewModel : ViewModelBase
{
    private readonly ICompareWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly RepositoryBarViewModel _repository;
    private CancellationTokenSource? _reading;
    private CompareResult? _result;
    private CompareView _view = CompareView.AB;
    private IReadOnlyList<CompareFileRowViewModel> _files = [];
    private CompareFileRowViewModel? _selected;
    private string? _message;
    private string _readAt = string.Empty;
    private bool _isActive;
    private bool _isLoading;

    public CompareViewModel(ICompareWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, RepositoryBarViewModel repository, CompareSidesViewModel sides)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _repository = repository;
        Sides = sides;
        ShowABCommand = new RelayCommand(() => SetView(CompareView.AB));
        ShowASinceBaseCommand = new RelayCommand(() => SetView(CompareView.ASinceBase), () => HasBase);
        ShowBSinceBaseCommand = new RelayCommand(() => SetView(CompareView.BSinceBase), () => HasBase);
        CancelCommand = new RelayCommand(Cancel);
        Sides.Changed += OnSidesChanged;
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _repository.Refreshed += OnRefreshed;
    }

    /// <summary>Raised when the diff pane should switch source: a file was chosen, or the mode was shown or hidden.</summary>
    public event EventHandler<CompareFileSelection?>? DiffSourceChanged;

    public CompareSidesViewModel Sides { get; }

    /// <summary>Opens the File tab from a file row's menu; set by the workspace.</summary>
    public FileHistoryEntry? FileEntry { get; set; }

    public IRelayCommand ShowABCommand { get; }

    public IRelayCommand ShowASinceBaseCommand { get; }

    public IRelayCommand ShowBSinceBaseCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetField(ref _isActive, value))
            {
                DiffSourceChanged?.Invoke(this, value ? Current : null);
                if (value)
                {
                    Start();
                }
            }
        }
    }

    public CompareView View => _view;

    public bool IsAB => _view == CompareView.AB;

    public bool IsASinceBase => _view == CompareView.ASinceBase;

    public bool IsBSinceBase => _view == CompareView.BSinceBase;

    /// <summary>The two "since base" views need a merge base.</summary>
    public bool HasBase => _result?.Base is not null;

    /// <summary>The summary, conflict and per-side lines of the last read.</summary>
    public CompareSummary Summary => new(_result, Sides.A.ShortText, Sides.B.ShortText);

    /// <summary>"Read at 14:02": other worktrees are not watched, so the pane says how fresh it is.</summary>
    public string ReadAt
    {
        get => _readAt;
        private set => SetField(ref _readAt, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetField(ref _isLoading, value);
    }

    /// <summary>An empty state or failure shown instead of the list, or null when there are files.</summary>
    public string? Message => _message ?? (_result is not null && _files.Count == 0 ? CompareText.Empty(_view) : null);

    public string More => _result is null ? string.Empty : CompareText.More(_result.Files(_view));

    public IReadOnlyList<CompareFileRowViewModel> Files => _files;

    public CompareFileRowViewModel? SelectedFile
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value) && _isActive)
            {
                DiffSourceChanged?.Invoke(this, Current);
            }
        }
    }

    /// <summary>The selected file's comparison, or null.</summary>
    public CompareFileSelection? Current =>
        _selected is { } row && _result is { } result && result.Trees(_view) is { } trees
            ? new CompareFileSelection(
                new CompareFileRequest(result.Request.SessionId, trees.From, trees.To, row.File),
                CompareText.Comparison(_view, Sides.A.ShortText, Sides.B.ShortText),
                $"{row.File.Path}  -  {CompareText.Comparison(_view, Sides.A.ShortText, Sides.B.ShortText)}",
                CompareStarts.For(result, _view, _sessions.Current?.Session.Root))
            : null;

    /// <summary>Reloads the sides on offer, then reads the comparison. A newer call cancels this one.</summary>
    public async Task RefreshAsync()
    {
        _reading?.Cancel();
        _reading?.Dispose();
        var source = _reading = new CancellationTokenSource();
        IsLoading = true;
        try
        {
            await Sides.LoadAsync(source.Token);
            if (Sides.Request is not { } request)
            {
                Show(null, _workflow.CurrentSessionId is null ? CompareText.NoRepository : Sides.IsSame ? CompareText.Same : CompareText.ChooseB);
                return;
            }

            var read = await _workflow.ReadAsync(request, source.Token);
            if (!source.IsCancellationRequested && !IsDisposed && read.Status != CompareReadStatus.Obsolete)
            {
                Show(read.Value, read.Status == CompareReadStatus.Failed ? $"Could not compare: {read.Message}" : null);
                ReadAt = $"Read at {DateTime.Now:HH:mm}";
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded or cancelled; the newer read (if any) owns the pane.
        }
        finally
        {
            if (ReferenceEquals(_reading, source))
            {
                IsLoading = false;
            }
        }
    }

    private void Show(CompareResult? result, string? message)
    {
        _result = result;
        _message = message;
        if (result is not null && !HasBase && _view != CompareView.AB)
        {
            _view = CompareView.AB;
        }

        RebuildFiles();
        Raise(nameof(HasBase));
        Raise(nameof(Summary));

        ShowASinceBaseCommand.NotifyCanExecuteChanged();
        ShowBSinceBaseCommand.NotifyCanExecuteChanged();
    }

    // Keeps the selected path when it is still listed, else selects the first file.
    private void RebuildFiles()
    {
        var keep = _selected?.File.Path;
        var files = _result?.Files(_view).Files ?? [];
        var conflicts = _result?.Conflicts.Paths.ToHashSet(StringComparer.Ordinal) ?? [];
        _files = files.Select(file => new CompareFileRowViewModel(
            new CommitFileRowViewModel(file), _result!.BothChanged.Contains(file.Path), conflicts.Contains(file.Path))).ToArray();
        foreach (var name in new[] { nameof(Files), nameof(Message), nameof(More), nameof(View), nameof(IsAB), nameof(IsASinceBase), nameof(IsBSinceBase) })
        {
            Raise(name);
        }

        _selected = null;
        SelectedFile = _files.FirstOrDefault(row => row.File.Path == keep) ?? _files.FirstOrDefault();
        if (_selected is null && _isActive)
        {
            DiffSourceChanged?.Invoke(this, null);
        }
    }

    private void SetView(CompareView view)
    {
        if (_view != view)
        {
            _view = view;
            RebuildFiles();
        }
    }

    private void Cancel()
    {
        _reading?.Cancel();
        IsLoading = false;
    }

    private void Start() => Background.Run(RefreshAsync, _state.Report);

    private void OnSidesChanged(object? sender, EventArgs e)
    {
        if (_isActive)
        {
            Start();
        }
    }

    // The open worktree changed, or F5 / focus asked for a refresh: other worktrees are not watched, so read again.
    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => OnRefreshed(sender, EventArgs.Empty);

    private void OnRefreshed(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            if (_isActive)
            {
                Start();
            }
        });

    protected override void OnDisposed()
    {
        Sides.Changed -= OnSidesChanged;
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _repository.Refreshed -= OnRefreshed;
        _reading?.Cancel();
        _reading?.Dispose();
        Sides.Dispose();
    }
}
