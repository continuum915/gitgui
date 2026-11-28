using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// The open repository: pending path input, open/refresh/recent intents, the active branch context, and what
/// the window shows before anything is open (Git missing, or no repository yet).
/// </summary>
public sealed class RepositoryBarViewModel : ViewModelBase
{
    private readonly IRepositoryOpenWorkflow _open;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private RepositorySnapshot? _snapshot;
    private string _pendingPath = string.Empty;
    private IReadOnlyList<string> _recents = Array.Empty<string>();
    private GitAvailability? _git;
    private bool _started;

    public RepositoryBarViewModel(
        IRepositoryOpenWorkflow open,
        IRepositorySessionService sessions,
        OperationStateViewModel state,
        RepositoryFolderViewModel folder)
    {
        Folder = folder;
        _open = open;
        _sessions = sessions;
        _state = state;
        _snapshot = sessions.Current;
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;

        StartCommand = new AsyncActionCommand(_ => StartAsync(), state.Report);
        CheckGitAgainCommand = new AsyncActionCommand(_ => StartAsync(), state.Report, _ => CanOpen);
        OpenCommand = new AsyncActionCommand(_ => OpenAsync(PendingPath), state.Report, _ => CanOpen);
        OpenRecentCommand = new AsyncActionCommand(path => OpenAsync(path as string ?? string.Empty), state.Report, _ => CanOpen);
        RefreshCommand = new AsyncActionCommand(_ => RefreshAsync(), state.Report, _ => CanOpen && _snapshot is not null);
        FocusRefreshCommand = new AsyncActionCommand(_ => RefreshQuietlyAsync(), state.Report, _ => CanOpen && _snapshot is not null);
    }

    /// <summary>
    /// Raised after F5 or a focus refresh, even when the open worktree had nothing new (no snapshot change), so views that
    /// read other worktrees (Compare) can read them again.
    /// </summary>
    public event EventHandler? Refreshed;

    /// <summary>Finds Git, then reopens the last repository. Run once when the window opens.</summary>
    public AsyncActionCommand StartCommand { get; }

    /// <summary>From the "Git missing" empty state: looks for Git again, so installing it needs no restart.</summary>
    public AsyncActionCommand CheckGitAgainCommand { get; }

    public AsyncActionCommand OpenCommand { get; }

    public AsyncActionCommand OpenRecentCommand { get; }

    public AsyncActionCommand RefreshCommand { get; }

    /// <summary>Run when the window regains focus: picks up edits made in other tools without any prompt.</summary>
    public AsyncActionCommand FocusRefreshCommand { get; }

    /// <summary>The open repository's folder on disk (Open in Explorer, Open in Terminal).</summary>
    public RepositoryFolderViewModel Folder { get; }

    /// <summary>Editable input only. It never decides what an action targets; opening validates it first.</summary>
    public string PendingPath
    {
        get => _pendingPath;
        set => SetField(ref _pendingPath, value);
    }

    public IReadOnlyList<string> Recents
    {
        get => _recents;
        private set => SetField(ref _recents, value);
    }

    public string ActiveRoot => _snapshot?.Session.Root ?? string.Empty;

    /// <summary>The open repository's folder name, for headers and the picker.</summary>
    public string RepositoryName => _snapshot is { } s ? Path.GetFileName(s.Session.Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) : "No repository";

    public string Branch => BranchPresentation.Branch(_snapshot);

    /// <summary>The pickers cap long names with an ellipsis, so their tooltips give them in full.</summary>
    public string RepositoryTip => _snapshot is null ? "Open a repository" : $"Open or switch repository: {RepositoryName}";

    public string BranchTip => _snapshot is null ? "Switch branch" : $"Switch branch: {Branch}";

    /// <summary>The OS window title (taskbar, Alt+Tab): "ledger-service · main — Git GUI".</summary>
    /// <summary>The name in the app's title bar: the repository, or the app before one is open.</summary>
    public string TitleName => _snapshot is null ? "Git GUI" : RepositoryName;

    public string WindowTitle => _snapshot is null ? "Git GUI" : $"{RepositoryName} · {Branch} — Git GUI";

    public string Note => BranchPresentation.Note(_snapshot);

    public bool HasRepository => _snapshot is not null;

    /// <summary>The Git in use, for Help → About: "2.47.1 (C:\Program Files\Git\cmd\git.exe)"; null until a repository is open.</summary>
    public string? GitDescription => _snapshot?.Session.Executable is { } git ? $"{git.Version} ({git.ExecutablePath})" : null;

    /// <summary>No usable Git: the window shows the "Git missing" state and the repository actions are off.</summary>
    public bool IsGitMissing => _git?.IsMissing == true;

    /// <summary>The "no repository open" state; hidden until startup has tried to reopen the last one.</summary>
    public bool ShowsWelcome => _started && _snapshot is null && !IsGitMissing;

    public string? GitMessage => _git?.Message;

    public string? GitDetails => _git?.Details;

    private bool CanOpen => !_state.IsBusy;

    private async Task StartAsync()
    {
        try
        {
            SetGit(await _sessions.CheckGitAsync());
            if (IsGitMissing)
            {
                return;
            }

            var outcome = await _open.StartAsync();
            Recents = _open.Recents;
            if (outcome is not null)
            {
                _state.Show(outcome);
            }

            PendingPath = _snapshot?.Session.Root ?? PendingPath;
        }
        finally
        {
            _started = true;
            Raise(nameof(ShowsWelcome));
        }
    }

    private async Task OpenAsync(string candidatePath)
    {
        var outcome = await _open.OpenAsync(candidatePath);
        Recents = _open.Recents;
        _state.Show(outcome);

        if (outcome.IsSuccess)
        {
            PendingPath = _snapshot?.Session.Root ?? candidatePath;
        }
    }

    /// <summary>
    /// Opens <paramref name="path"/> once no other operation runs. For the Open dialog: closing the folder picker
    /// re-activates the window, whose focus refresh would otherwise make <see cref="OpenCommand"/> silently do nothing.
    /// </summary>
    public async Task OpenWhenIdleAsync(string path)
    {
        PendingPath = path;
        while (_state.IsBusy)
        {
            await WhenIdleAsync();
        }

        await OpenCommand.ExecuteAsync(null);
    }

    private async Task WhenIdleAsync()
    {
        var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnBusyChanged(object? sender, EventArgs e)
        {
            if (!_state.IsBusy)
            {
                idle.TrySetResult();
            }
        }

        _state.IsBusyChanged += OnBusyChanged;
        try
        {
            OnBusyChanged(this, EventArgs.Empty); // it may have ended before the subscription
            await idle.Task;
        }
        finally
        {
            _state.IsBusyChanged -= OnBusyChanged;
        }
    }

    /// <summary>Picks up the recent list after another workflow (clone, new repository) opened a repository.</summary>
    public void SyncRecents() => Recents = _open.Recents;

    private async Task RefreshAsync()
    {
        _state.Show(await _sessions.RefreshAsync());
        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    // Silent unless it fails: a routine "Status is up to date." on every focus would overwrite the last real message.
    private async Task RefreshQuietlyAsync()
    {
        var outcome = await _sessions.RefreshAsync();
        if (outcome.Status == OperationStatus.Failed)
        {
            _state.Show(outcome);
        }

        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    private void SetGit(GitAvailability git)
    {
        _git = git;
        Raise(nameof(IsGitMissing));
        Raise(nameof(GitMessage));
        Raise(nameof(GitDetails));
        Raise(nameof(ShowsWelcome));
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot)
    {
        _snapshot = snapshot;
        Raise(nameof(ActiveRoot));
        Raise(nameof(RepositoryName));
        Raise(nameof(Branch));
        Raise(nameof(RepositoryTip));
        Raise(nameof(BranchTip));
        Raise(nameof(WindowTitle));
        Raise(nameof(TitleName));
        Raise(nameof(Note));
        Raise(nameof(HasRepository));
        Raise(nameof(ShowsWelcome));
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        CheckGitAgainCommand.RaiseCanExecuteChanged();
        OpenCommand.RaiseCanExecuteChanged();
        OpenRecentCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        FocusRefreshCommand.RaiseCanExecuteChanged();
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
        Folder.Dispose();
    }
}
