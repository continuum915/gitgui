using GitGui.App.Commands;
using GitGui.Application.Rebase;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Continue and Skip… in the operation bar for a paused rebase, cherry-pick or revert,
/// so the bar never sends anyone to a terminal. Continue keeps each commit's message; Skip asks first.
/// </summary>
public sealed class OperationStepsViewModel : ViewModelBase
{
    private readonly IContinueWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private RepositorySnapshot? _snapshot;

    public OperationStepsViewModel(IContinueWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _snapshot = sessions.Current;
        ContinueCommand = new AsyncActionCommand(_ => ContinueAsync(), state.Report, _ => ContinueHint is null);
        SkipCommand = new AsyncActionCommand(_ => SkipAsync(), state.Report, _ => SkipHint is null);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after Continue or Skip ran, so the workspace can select the next conflict.</summary>
    public event EventHandler<RebaseRun>? Stepped;

    public AsyncActionCommand ContinueCommand { get; }

    public AsyncActionCommand SkipCommand { get; }

    /// <summary>Offers "Force push…" when a finished rebase rewrote pushed commits. Set by <see cref="FollowUps"/>.</summary>
    public Func<ToastAction?>? ForcePushOffer { get; set; }

    /// <summary>The paused rebase, cherry-pick or revert; null for none or a merge (which finishes by committing).</summary>
    public GitOperationProgress? Operation => _snapshot?.Status is { InProgressOperation: GitOperationKind.Rebase or GitOperationKind.CherryPick or GitOperationKind.Revert } status
        ? status.Operation ?? new GitOperationProgress(status.InProgressOperation)
        : null;

    public bool IsVisible => Operation is not null;

    /// <summary>"Continue rebase", "Continue cherry-pick", "Continue revert" (the palette's label).</summary>
    public string ContinueLabel => $"Continue {Operation?.Kind.Noun() ?? "rebase"}";

    /// <summary>Why Continue cannot run now; null when it can. A cherry-pick or revert left empty can only be skipped.</summary>
    public string? ContinueHint => Conflicts switch
    {
        _ when SkipHint is { } hint => hint,
        0 when _snapshot is { } snapshot && OperationBarText.IsEmptyPick(snapshot.Status, Operation!) => "Nothing to commit: skip it",
        0 => null,
        1 => "Resolve 1 conflict first",
        var count => $"Resolve {count} conflicts first"
    };

    public string ContinueTooltip => ContinueHint ?? $"Commit this step with its original message and go on (git {Operation?.Kind.Noun()} --continue)";

    /// <summary>Why Skip cannot run now; null when it can.</summary>
    public string? SkipHint => Operation is null ? "Nothing is in progress"
        : _state.IsBusy ? "Another operation is running"
        : _snapshot is { IsStale: true } ? "Status is outdated. Refresh first" : null;

    public string SkipTooltip => SkipHint ?? $"Leave {Name(Operation!)} out and go on (git {Operation!.Kind.Noun()} --skip)";

    private int Conflicts => _snapshot?.Status.Files.Count(file => file.IsUnmerged) ?? 0;

    /// <summary>The confirmation (Warning tone): which commit is left out, that its resolutions go, and the command.</summary>
    public static DialogViewModel SkipDialog(GitOperationProgress operation)
    {
        var noun = operation.Kind.Noun();
        var left = operation.Kind switch
        {
            GitOperationKind.Rebase => "It is left out of the rebased branch",
            GitOperationKind.CherryPick => "It is not cherry-picked",
            _ => "It is not reverted"
        };
        var dialog = new DialogViewModel($"Skip {Name(operation)}?", DialogTone.Warning) { Command = $"git {noun} --skip" };
        dialog.Callouts.Add(new Callout(CalloutKind.Warn, $"{left}, and your resolutions for it are discarded."));
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Skip commit", DialogViewModel.Confirmed, DialogButtonKind.Danger);
        return dialog;
    }

    /// <summary>"a1b2c3d Fix the parser", or "this commit" when Git did not say which.</summary>
    public static string Name(GitOperationProgress operation) => operation.CurrentCommitId is { Length: >= 7 } id
        ? $"{id[..7]} {operation.CurrentSubject}".TrimEnd()
        : "this commit";

    private Task ContinueAsync() => RunAsync(_workflow.ContinueAsync);

    private async Task SkipAsync()
    {
        if (Operation is { } operation && await _overlay.ShowAsync(SkipDialog(operation)) == DialogViewModel.Confirmed)
        {
            await RunAsync(_workflow.SkipAsync);
        }
    }

    private async Task RunAsync(Func<OperationStepRequest, CancellationToken, Task<RebaseRun>> step)
    {
        if (_sessions.Current is not { } snapshot || Operation is not { } operation)
        {
            return;
        }

        var run = await step(new OperationStepRequest(snapshot.Session.Id, snapshot.Revision, operation.Kind, operation.CurrentCommitId), CancellationToken.None);
        _state.Show(run.Outcome, run.Result is { RewroteUpstreamCommits: true } ? ForcePushOffer?.Invoke() : null);
        Stepped?.Invoke(this, run);
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(() =>
    {
        _snapshot = snapshot;
        foreach (var name in new[] { nameof(Operation), nameof(IsVisible), nameof(ContinueLabel) })
        {
            Raise(name);
        }

        OnBusyChanged(this, EventArgs.Empty);
    });

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        ContinueCommand.RaiseCanExecuteChanged();
        SkipCommand.RaiseCanExecuteChanged();
        foreach (var name in new[] { nameof(ContinueHint), nameof(ContinueTooltip), nameof(SkipHint), nameof(SkipTooltip) })
        {
            Raise(name);
        }
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
    }
}
