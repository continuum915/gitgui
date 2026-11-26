using GitGui.App.Commands;
using GitGui.Application.CommitActions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>Where a reset goes: a commit id and how the dialog and toast name it ("a1b2c3d" and its subject, or "origin/main").</summary>
public sealed record ResetTarget(string CommitId, string Name, string? Subject = null);

/// <summary>
/// "Reset &lt;branch&gt; to here…" from a History row and the palette, and "Reset &lt;branch&gt; to origin/&lt;branch&gt;…":
/// the reset dialog (modes, the danger form for hard with the backup), then the run, with Undo and Force push… on the
/// toast.
/// </summary>
public sealed class ResetViewModel : ViewModelBase
{
    private const double DialogWidth = 620;
    private const double DialogHeight = 760;

    private readonly IResetWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public ResetViewModel(IResetWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(target => ShowAsync((ResetTarget)target!), state.Report, target => target is ResetTarget { CommitId: var id } && Reason(id) is null);
        ShowUpstreamCommand = new AsyncActionCommand(_ => ShowUpstreamAsync(), state.Report, _ => UpstreamHint is null);
        _sessions.SnapshotChanged += OnAvailabilityChanged;
        _state.IsBusyChanged += OnAvailabilityChanged;
    }

    /// <summary>Raised with the commit HEAD now points at after a reset or its Undo, so History can select that row.</summary>
    public event EventHandler<string>? Moved;

    /// <summary>Parameter: the <see cref="ResetTarget"/>.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Resets the current branch to its upstream.</summary>
    public AsyncActionCommand ShowUpstreamCommand { get; }

    /// <summary>Offers "Force push…" when pushed commits left the branch. Set by <see cref="FollowUps"/>.</summary>
    public Func<ToastAction?>? ForcePushOffer { get; set; }

    /// <summary>Why resetting is unavailable now, or null.</summary>
    public string? Hint => _sessions.Current is not { } snapshot
        ? "Open a repository first"
        : _state.IsBusy ? "Another operation is running" : ResetWorkflow.Refusal(snapshot.Status);

    /// <summary>The branch as menus name it: "main", or "HEAD" when detached.</summary>
    public string Branch => _sessions.Current?.Status.Branch is { IsDetached: false } branch ? branch.Head : "HEAD";

    /// <summary>"Reset main to origin/main…" for the palette.</summary>
    public string UpstreamLabel => $"Reset {Branch} to {_sessions.Current?.Status.Branch.Upstream ?? "its upstream"}…";

    /// <summary>The current branch has an upstream that points at another commit (the palette offers resetting to it).</summary>
    public bool IsUpstreamElsewhere => _sessions.Current?.Status.Branch is { IsDetached: false, HasUpstream: true } branch && branch.AheadBy + branch.BehindBy > 0;

    /// <summary>Why resetting to the upstream is unavailable (none, or already there), or null.</summary>
    public string? UpstreamHint => Hint ?? (IsUpstreamElsewhere ? null : $"{Branch} has no upstream at another commit");

    /// <summary>Why HEAD can't be reset to <paramref name="commitId"/> now ("This is where main already is"), or null.</summary>
    public string? Reason(string commitId) => Hint ?? (_sessions.Current is { } snapshot ? ResetWorkflow.Refusal(snapshot.Status, commitId) : null);

    private async Task ShowUpstreamAsync()
    {
        if (await _workflow.UpstreamTipAsync() is not { } tip || _sessions.Current?.Status.Branch.Upstream is not { } upstream)
        {
            _state.Show(OperationOutcome.Rejected("Reset", "The upstream branch could not be read. Fetch, then try again."));
            return;
        }

        await ShowAsync(new ResetTarget(tip, upstream));
    }

    private async Task ShowAsync(ResetTarget target)
    {
        var read = await _workflow.PreviewAsync(target.CommitId);
        if (read.Preview is null || _sessions.Current is not { } opened)
        {
            _state.Show(OperationOutcome.Rejected("Reset", $"The reset could not be previewed. {read.Problem ?? "Open a repository first."}") with { Details = read.Details });
            return;
        }

        var (dialog, form) = Dialog(opened, read.Preview, target);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var request = form.Request;
        var run = await _workflow.ResetAsync(new ResetIntent(snapshot.Session.Id, snapshot.Revision, request, form.Preview, target.Name));
        if (run is { Outcome.IsSuccess: true, Result: { } result })
        {
            Finished(request, result, run.Outcome, form.Preview.Pushed > 0);
            Moved?.Invoke(this, target.CommitId);
        }
        else
        {
            _state.Show(run.Outcome);
        }
    }

    // The toast: Undo for soft and mixed; Force push… when pushed commits left the branch.
    private void Finished(ResetRequest request, ResetResult result, OperationOutcome outcome, bool rewrotePushed)
    {
        var undo = request.Mode != ResetMode.Hard
            ? new ToastAction("Undo", new AsyncActionCommand(_ => UndoAsync(request, result), _state.Report))
            : null;
        _state.Show(outcome, undo, rewrotePushed ? ForcePushOffer?.Invoke() : null);
    }

    private async Task UndoAsync(ResetRequest request, ResetResult result)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var outcome = await _workflow.UndoAsync(new ResetUndo(snapshot.Session.Id, snapshot.Revision, request, result));
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Moved?.Invoke(this, result.OldHeadId);
        }
    }

    /// <summary>The reset dialog for <paramref name="preview"/>: Info, Warning with pushed commits, the danger form for hard.</summary>
    public static (DialogViewModel Dialog, ResetForm Form) Dialog(RepositorySnapshot snapshot, ResetPreview preview, ResetTarget target)
    {
        var branch = snapshot.Status.Branch;
        var form = new ResetForm(new ResetContext(branch.IsDetached ? null : branch.Head, target.Name, target.Subject), preview);
        var dialog = new DialogViewModel(form.Title) { Body = form, Command = form.Command, Width = DialogWidth, MaxHeight = DialogHeight };
        form.PropertyChanged += (_, _) => Sync(dialog, form);
        Sync(dialog, form);
        return (dialog, form);
    }

    private static void Sync(DialogViewModel dialog, ResetForm form)
    {
        dialog.Tone = form.IsHard ? DialogTone.Danger : form.PushedCallout is not null ? DialogTone.Warning : DialogTone.Info;
        dialog.Command = form.Command;
        if (dialog.Buttons.LastOrDefault()?.Label != form.ActionLabel)
        {
            dialog.Buttons.Clear();
            dialog.AddButton("Cancel", "cancel");
            dialog.AddButton(form.ActionLabel, DialogViewModel.Confirmed, form.IsHard ? DialogButtonKind.Danger : DialogButtonKind.Primary);
        }
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e) => RunOnUiContext(() =>
    {
        ShowCommand.RaiseCanExecuteChanged();
        ShowUpstreamCommand.RaiseCanExecuteChanged();
        foreach (var name in new[] { nameof(Hint), nameof(Branch), nameof(UpstreamLabel), nameof(IsUpstreamElsewhere), nameof(UpstreamHint) })
        {
            Raise(name);
        }
    });

    private void OnAvailabilityChanged(object? sender, RepositorySnapshot? snapshot) => OnAvailabilityChanged(sender, EventArgs.Empty);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnAvailabilityChanged;
        _state.IsBusyChanged -= OnAvailabilityChanged;
    }
}
