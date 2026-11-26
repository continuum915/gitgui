using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Sessions;
using GitGui.Application.Stashes;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The repository's stashes, newest first, for the sidebar's STASHES section. Like the sidebar's branch list it
/// reloads when the repository snapshot changes; a drop does not change the snapshot, so stash actions call
/// <see cref="Reload"/>. A stale result (the repository moved on while Git ran) is never shown. Clicking a row shows
/// that stash in the main pane through <see cref="Detail"/>.
/// </summary>
public sealed class StashesViewModel : ViewModelBase
{
    private readonly IStashWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private CancellationTokenSource? _loading;
    private StashScope? _loadedScope;
    private IReadOnlyList<SidebarStashRow> _rows = [];
    private string? _note;
    private bool _isActive = true;

    public StashesViewModel(IStashWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, StashActionsViewModel actions)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        Actions = actions;
        Detail = new StashDetailsViewModel(workflow, actions);
        // Not an async command: that would disable every row while a stash loads; the latest click wins instead.
        SelectCommand = new RelayCommand<SidebarStashRow?>(row => Start(() => SelectAsync(row)));
        Detail.PropertyChanged += OnDetailChanged;
        _sessions.SnapshotChanged += OnSnapshotChanged;
        Actions.Changed += OnStashesChanged;
    }

    /// <summary>Save (the toolbar button and the palette run it), restore and drop.</summary>
    public StashActionsViewModel Actions { get; }

    /// <summary>The stash the main pane shows, if any.</summary>
    public StashDetailsViewModel Detail { get; }

    /// <summary>Parameter: a <see cref="SidebarStashRow"/>. Shows that stash in the main pane.</summary>
    public IRelayCommand<SidebarStashRow?> SelectCommand { get; }

    public IReadOnlyList<SidebarStashRow> Rows
    {
        get => _rows;
        private set
        {
            SetField(ref _rows, value);
            Raise(nameof(Count));
        }
    }

    public int Count => _rows.Count;

    /// <summary>"No stashes", or why the list could not be read; null while there is nothing to say.</summary>
    public string? Note
    {
        get => _note;
        private set
        {
            SetField(ref _note, value);
            Raise(nameof(HasNote));
        }
    }

    public bool HasNote => _note is not null;

    /// <summary>Loads only while shown (the sidebar is visible); showing it again catches up.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetField(ref _isActive, value) && value)
            {
                Start(() => EnsureLoadedAsync());
            }
        }
    }

    /// <summary>Reads the list again even if the snapshot did not change (after a stash is saved, restored or dropped).</summary>
    public void Reload()
    {
        _loadedScope = null;
        Start(() => EnsureLoadedAsync());
    }

    /// <param name="evenWhenHidden">The palette lists stashes while the sidebar is hidden.</param>
    public async Task EnsureLoadedAsync(bool evenWhenHidden = false)
    {
        var scope = _workflow.CurrentScope;
        if (scope is null)
        {
            _loadedScope = null;
            Rows = [];
            Note = null;
            Detail.Clear();
            return;
        }

        // Another repository's stash must not stay in the main pane while this list loads.
        Detail.LeaveOtherSessions(scope);
        if (scope == _loadedScope || !(_isActive || evenWhenHidden))
        {
            return;
        }

        _loading?.Cancel();
        _loading?.Dispose();
        var source = _loading = new CancellationTokenSource();
        var result = await _workflow.LoadAsync(scope, source.Token);
        if (source.IsCancellationRequested || IsDisposed)
        {
            return;
        }

        if (result.Status == StashReadStatus.Loaded)
        {
            _loadedScope = scope;
            Detail.Follow(scope, result.Value!);
            Fill(result.Value!);
        }
        else if (result.Status == StashReadStatus.Failed)
        {
            Rows = [];
            Note = $"Could not read the stashes: {result.Message}";
        }
    }

    private void Fill(IReadOnlyList<GitStash> stashes)
    {
        var now = DateTimeOffset.Now;
        Rows = stashes.Select(stash => new SidebarStashRow(stash, now) { IsSelected = stash.Id == Detail.Stash?.Id }).ToArray();
        Note = stashes.Count == 0 ? "No stashes" : null;
    }

    private Task SelectAsync(SidebarStashRow? row) =>
        row is null || _workflow.CurrentScope is not { } scope ? Task.CompletedTask : Detail.ShowAsync(scope, row.Stash);

    private void OnDetailChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StashDetailsViewModel.Stash))
        {
            foreach (var row in _rows)
            {
                row.IsSelected = row.Stash.Id == Detail.Stash?.Id;
            }
        }
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(() => Start(() => EnsureLoadedAsync()));

    private void OnStashesChanged(object? sender, EventArgs e) => RunOnUiContext(Reload);

    private void Start(Func<Task> work) => Background.Run(work, _state.Report);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        Actions.Changed -= OnStashesChanged;
        Detail.PropertyChanged -= OnDetailChanged;
        _loading?.Cancel();
        _loading?.Dispose();
        Detail.Dispose();
        Actions.Dispose();
    }
}
