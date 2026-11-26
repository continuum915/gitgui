using GitGui.App.Commands;
using GitGui.Application.Merge;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The bar under the toolbar while a merge, rebase, cherry-pick or revert is paused, including one started in a
/// terminal: what is going on, how far along it is, Continue and Skip… (<see cref="Steps"/>), and Abort behind a warning
///.
/// </summary>
public sealed class OperationBarViewModel : ViewModelBase
{
    private readonly IAbortWorkflow _abort;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private RepositorySnapshot? _snapshot;

    public OperationBarViewModel(IAbortWorkflow abort, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, OperationStepsViewModel steps)
    {
        _abort = abort;
        Steps = steps;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _snapshot = sessions.Current;
        AbortCommand = new AsyncActionCommand(_ => AbortAsync(), state.Report, _ => CanAbort);
        CommitMergeCommand = new AsyncActionCommand(_ => { CommitRequested?.Invoke(this, EventArgs.Empty); return Task.CompletedTask; }, state.Report, _ => CanCommitMerge);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    public AsyncActionCommand AbortCommand { get; }

    /// <summary>Continue and Skip… for a rebase, cherry-pick or revert.</summary>
    public OperationStepsViewModel Steps { get; }

    /// <summary>Takes the user to the composer, which commits the merge (enabled once no conflicts are left).</summary>
    public AsyncActionCommand CommitMergeCommand { get; }

    /// <summary>Raised by Commit merge, so the workspace can show Changes and focus the summary.</summary>
    public event EventHandler? CommitRequested;

    public bool CanCommitMerge => IsMerge && _snapshot?.Status.Files.Any(file => file.IsUnmerged) == false && !_state.IsBusy;

    public string CommitMergeTooltip => CanCommitMerge
        ? "Write or check the merge message, then commit"
        : "Resolve every conflict and mark it resolved first";

    /// <summary>The operation shown, or null when the bar is hidden.</summary>
    public GitOperationProgress? Operation => _snapshot?.Status is { InProgressOperation: not GitOperationKind.None } status
        ? status.Operation ?? new GitOperationProgress(status.InProgressOperation)
        : null;

    public bool IsVisible => Operation is not null;

    public bool IsMerge => Operation?.Kind == GitOperationKind.Merge;

    public bool IsRebase => Operation?.Kind == GitOperationKind.Rebase;

    public bool IsPick => Operation?.Kind is GitOperationKind.CherryPick or GitOperationKind.Revert;

    public string Title => Operation is { } operation ? OperationBarText.Title(_snapshot!.Status, operation) : string.Empty;

    public string Detail => Operation is { } operation ? OperationBarText.Detail(_snapshot!.Status, operation) : string.Empty;

    public bool HasDetail => Detail.Length > 0;

    public string Hint => Operation is { } operation ? OperationBarText.Hint(_snapshot!.Status, operation) : string.Empty;

    public string AbortLabel => Operation is { } operation ? $"Abort {operation.Kind.Noun()}…" : "Abort…";

    /// <summary>Why Abort cannot run now, for the palette; null when it can.</summary>
    public string? AbortHint => !IsVisible ? "Nothing is in progress" : _state.IsBusy ? "Another operation is running" : null;

    private bool CanAbort => IsVisible && !_state.IsBusy && _snapshot is { IsStale: false };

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

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(() =>
    {
        _snapshot = snapshot;
        foreach (var name in new[] { nameof(Operation), nameof(IsVisible), nameof(IsMerge), nameof(IsRebase), nameof(IsPick), nameof(Title), nameof(Detail), nameof(HasDetail), nameof(Hint), nameof(AbortLabel), nameof(CanCommitMerge), nameof(CommitMergeTooltip) })
        {
            Raise(name);
        }

        OnBusyChanged(this, EventArgs.Empty);
    });

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        AbortCommand.RaiseCanExecuteChanged();
        CommitMergeCommand.RaiseCanExecuteChanged();
        Raise(nameof(AbortHint));
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
        Steps.Dispose();
    }
}
