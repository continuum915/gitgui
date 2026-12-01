using GitGui.App.Commands;
using GitGui.Application.Merge;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>The bar's buttons that other view models own: Continue and Skip, the all-files choices, Discard all.</summary>
public sealed record OperationBarParts(OperationStepsViewModel Steps, ConflictAllFilesViewModel AllFiles, DiscardViewModel Discard);

/// <summary>
/// The bar under the toolbar while a merge, rebase, cherry-pick or revert is paused, including one started in a
/// terminal: what is going on, how far along it is, Continue and Skip… (<see cref="Steps"/>), and Abort behind a warning.
/// It also shows while restored uncommitted changes (usually a pull's automatic stash) conflict with nothing in
/// progress: which side is which, and Discard all in place of Abort. When the last conflict of a pull's stash is
/// resolved, it offers to drop the stash Git kept. While there are conflicts it offers the all-files choices
/// (<see cref="AllFiles"/>).
/// </summary>
public sealed class OperationBarViewModel : ViewModelBase
{
    private readonly IAbortWorkflow _abort;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private RepositorySnapshot? _snapshot;
    private GitUncommittedConflict? _kept;
    private StashActionsViewModel? _stashes;

    public OperationBarViewModel(
        IAbortWorkflow abort,
        IRepositorySessionService sessions,
        OperationStateViewModel state,
        OverlayViewModel overlay,
        OperationBarParts parts)
    {
        _abort = abort;
        (Steps, AllFiles, Discard) = parts;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _snapshot = sessions.Current;
        AbortCommand = new AsyncActionCommand(_ => AbortAsync(), state.Report, _ => CanAbort);
        CommitMergeCommand = new AsyncActionCommand(_ => { CommitRequested?.Invoke(this, EventArgs.Empty); return Task.CompletedTask; }, state.Report, _ => CanCommitMerge);
        DropKeptCommand = new AsyncActionCommand(_ => DropKeptAsync(), state.Report, _ => _kept is not null && _stashes?.ChangeHint is null);
        KeepStashCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(Forget);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    public AsyncActionCommand AbortCommand { get; }

    /// <summary>Continue and Skip… for a rebase, cherry-pick or revert.</summary>
    public OperationStepsViewModel Steps { get; }

    /// <summary>"Use pulled in all files…" / "Use your edits in all files…", while there are conflicts.</summary>
    public ConflictAllFilesViewModel AllFiles { get; }

    /// <summary>Discard all changes…, offered in place of Abort for restored uncommitted changes.</summary>
    public DiscardViewModel Discard { get; }

    /// <summary>Takes the user to the composer, which commits the merge (enabled once no conflicts are left).</summary>
    public AsyncActionCommand CommitMergeCommand { get; }

    /// <summary>Drops the stash a pull restored, once its conflicts are resolved (asks first).</summary>
    public AsyncActionCommand DropKeptCommand { get; }

    /// <summary>Keeps that stash and hides the offer.</summary>
    public CommunityToolkit.Mvvm.Input.RelayCommand KeepStashCommand { get; }

    /// <summary>Raised by Commit merge, so the workspace can show Changes and focus the summary.</summary>
    public event EventHandler? CommitRequested;

    public bool CanCommitMerge => IsMerge && _snapshot?.Status.Files.Any(file => file.IsUnmerged) == false && !_state.IsBusy;

    public string CommitMergeTooltip => CanCommitMerge
        ? "Write or check the merge message, then commit"
        : "Resolve every conflict and mark it resolved first";

    /// <summary>The operation shown, or null when none is in progress.</summary>
    public GitOperationProgress? Operation => _snapshot?.Status is { InProgressOperation: not GitOperationKind.None } status
        ? status.Operation ?? new GitOperationProgress(status.InProgressOperation)
        : null;

    /// <summary>Restored uncommitted changes conflict and nothing is in progress.</summary>
    public GitUncommittedConflict? Uncommitted => Operation is null ? _snapshot?.Status.Uncommitted : null;

    public bool IsUncommitted => Uncommitted is not null;

    /// <summary>A pull's restored stash was fully resolved; Git still keeps the stash.</summary>
    public bool IsKept => Operation is null && !IsUncommitted && _kept is not null;

    public bool IsOperation => Operation is not null;

    public bool IsVisible => IsOperation || IsUncommitted || IsKept;

    public bool IsMerge => Operation?.Kind == GitOperationKind.Merge;

    public bool IsRebase => Operation?.Kind == GitOperationKind.Rebase;

    public bool IsPick => Operation?.Kind is GitOperationKind.CherryPick or GitOperationKind.Revert;

    /// <summary>The sides in plain words, as the conflict editor names them.</summary>
    public ConflictLabels Labels => ConflictLabels.From(_snapshot?.Status);

    public string Title => this switch
    {
        { Operation: { } operation } => OperationBarText.Title(_snapshot!.Status, operation),
        { Uncommitted: { } uncommitted } => OperationBarText.UncommittedTitle(_snapshot!.Status, uncommitted),
        { IsKept: true } => "Conflicts resolved · your edits are back in the working tree",
        _ => string.Empty
    };

    public string Detail => this switch
    {
        { Operation: { } operation } => OperationBarText.Detail(_snapshot!.Status, operation),
        { IsUncommitted: true } => OperationBarText.ConflictsLeft(_snapshot!.Status),
        _ => string.Empty
    };

    public bool HasDetail => Detail.Length > 0;

    public string Hint => this switch
    {
        { Operation: { } operation } => OperationBarText.Hint(_snapshot!.Status, operation),
        { IsUncommitted: true } => OperationBarText.Sides(Labels),
        { IsKept: true } => OperationBarText.KeptHint(_kept!),
        _ => string.Empty
    };

    public string AbortLabel => Operation is { } operation ? $"Abort {operation.Kind.Noun()}…" : "Abort…";

    /// <summary>Why Abort cannot run now, for the palette; null when it can.</summary>
    public string? AbortHint => !IsOperation ? "Nothing is in progress" : _state.IsBusy ? "Another operation is running" : null;

    private bool CanAbort => IsOperation && !_state.IsBusy && _snapshot is { IsStale: false };

    /// <summary>Connects the sidebar's stash actions, which Drop runs through (so the STASHES list reloads).</summary>
    public void AttachStashes(StashActionsViewModel stashes)
    {
        _stashes = stashes;
        _stashes.Changed += OnStashesChanged;
        DropKeptCommand.RaiseCanExecuteChanged();
    }

    /// <summary>The confirmation (Warning tone): what is lost, where the branch goes back to, and the command.</summary>
    public DialogViewModel AbortDialog(GitRepositoryStatus status, GitOperationProgress operation)
    {
        var noun = operation.Kind.Noun();
        var dialog = new DialogViewModel(OperationBarText.AbortTitle(status, operation), DialogTone.Warning) { Command = $"git {noun} --abort" };
        dialog.Callouts.Add(new Callout(CalloutKind.Warn, OperationBarText.AbortLoss(status, operation)));
        if (operation.HasAutostash)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info, "The uncommitted changes Git stashed when it started will be put back."));
        }

        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton($"Abort {noun}", DialogViewModel.Confirmed, DialogButtonKind.Danger);
        return dialog;
    }

    private async Task AbortAsync()
    {
        if (_snapshot is not { } shown || Operation is not { } operation)
        {
            return;
        }

        if (await _overlay.ShowAsync(AbortDialog(shown.Status, operation)) != DialogViewModel.Confirmed || _sessions.Current is not { } snapshot)
        {
            return;
        }

        _state.Show(await _abort.AbortAsync(new AbortRequest(snapshot.Session.Id, snapshot.Revision, operation.Kind)));
    }

    private async Task DropKeptAsync()
    {
        if (_kept?.Stash is { } stash && _stashes is not null && _stashes.DropCommand.CanExecute(stash))
        {
            await _stashes.DropCommand.ExecuteAsync(stash);
        }
    }

    private void Forget()
    {
        _kept = null;
        RaiseAll();
    }

    // Whatever the stash change was (this drop, or one from the sidebar), the offer is done.
    private void OnStashesChanged(object? sender, EventArgs e) => RunOnUiContext(() =>
    {
        if (_kept is not null)
        {
            Forget();
        }
    });

    // The offer appears when a pull's restored stash goes from conflicted to resolved with the edits still in the working
    // tree (not after Discard all, which leaves no tracked change), and goes with another repository or new conflicts.
    private void Track(RepositorySnapshot? before, RepositorySnapshot? after)
    {
        if (after is null || before?.Session.Id != after.Session.Id || after.Status.InProgressOperation != GitOperationKind.None
            || after.Status.Files.Any(file => file.IsUnmerged))
        {
            _kept = null;
            return;
        }

        if (before.Status.Uncommitted is { IsAutostash: true, HasStash: true } restored)
        {
            _kept = after.Status.Files.Any(file => !file.IsUntracked) ? restored : null;
        }
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(() =>
    {
        Track(_snapshot, snapshot);
        _snapshot = snapshot;
        RaiseAll();
    });

    private void RaiseAll()
    {
        Raise(string.Empty);
        OnBusyChanged(this, EventArgs.Empty);
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        AbortCommand.RaiseCanExecuteChanged();
        CommitMergeCommand.RaiseCanExecuteChanged();
        DropKeptCommand.RaiseCanExecuteChanged();
        Raise(nameof(AbortHint));
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
        if (_stashes is not null)
        {
            _stashes.Changed -= OnStashesChanged;
        }

        Steps.Dispose();
        AllFiles.Dispose();
    }
}
