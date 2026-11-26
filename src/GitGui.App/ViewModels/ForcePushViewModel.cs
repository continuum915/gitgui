using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Force push…" from the Push menu, a refused push's toast, the toast after amending a pushed commit, and the palette:
/// a warning dialog that lists what the push removes from the remote, then the push.
/// </summary>
public sealed class ForcePushViewModel : ViewModelBase
{
    private readonly IForcePushWorkflow _workflow;
    private readonly IFetchWorkflow _fetch;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public ForcePushViewModel(IForcePushWorkflow workflow, IFetchWorkflow fetch, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _fetch = fetch;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(_ => ShowAsync(), state.Report, _ => Hint is null);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnAvailabilityChanged;
    }

    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Set by the toolbar: fetching, offered on the toast when the lease no longer holds.</summary>
    public System.Windows.Input.ICommand? FetchCommand { get; set; }

    /// <summary>Set by <see cref="FollowUps"/>: "Remove lock file…" for a failure that names a lock file, or null.</summary>
    public Func<OperationOutcome, ToastAction?>? LockFileOffer { get; set; }

    /// <summary>Why force pushing is unavailable now, or null.</summary>
    public string? Hint => _sessions.Current is not { } snapshot
        ? "Open a repository first"
        : _state.IsBusy ? "Another operation is running" : ForcePushWorkflow.Refusal(snapshot.Status);

    /// <summary>"Force push main to origin/main…" for the menu and the palette.</summary>
    public string Label => _sessions.Current?.Status.Branch is { HasUpstream: true } branch
        ? $"Force push {branch.Head} to {branch.Upstream}…"
        : "Force push…";

    /// <summary>"Force push…" on a toast, or null when it would not be available.</summary>
    public ToastAction? Offer() => Hint is null ? new ToastAction("Force push…", ShowCommand) : null;

    public (DialogViewModel Dialog, ForcePushForm Form) Dialog(ForcePushPlan plan)
    {
        var form = new ForcePushForm(plan);
        var dialog = new DialogViewModel($"Force push {plan.Target.LocalBranch} to {plan.RemoteBranch}", DialogTone.Warning) { Body = form, Command = form.Command };
        form.CheckAgainCommand = new AsyncRelayCommand(() => CheckAgainAsync(form));
        form.PropertyChanged += (_, _) => Sync(dialog, form);
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Force push", DialogViewModel.Confirmed, DialogButtonKind.Danger, () => !form.IsChecking);
        return (dialog, form);
    }

    private async Task ShowAsync()
    {
        var read = await _workflow.ReadPlanAsync();
        if (read.Plan is not { } plan)
        {
            _state.Show(OperationOutcome.Rejected("Force push", read.Problem ?? "Nothing to force push.") with { Details = read.Details });
            return;
        }

        var (dialog, form) = Dialog(plan);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var outcome = await _workflow.PushAsync(new ForcePushRequest(snapshot.Session.Id, snapshot.Revision, form.Plan, form.Plain, ReportProgress()));

        // A lease that no longer holds, or a cancel after everything was sent: fetching settles it.
        var offersFetch = outcome.Status == OperationStatus.Rejected || outcome.SuggestsFetch;
        _state.Show(outcome, offersFetch && FetchCommand is { } fetch ? new ToastAction("Fetch", fetch) : LockFileOffer?.Invoke(outcome));
    }

    // Fetch, then read the plan again: a newer remote commit becomes the lease and shows up in the list.
    private async Task CheckAgainAsync(ForcePushForm form)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        form.IsChecking = true;
        try
        {
            var fetched = await _fetch.FetchAsync(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision, ReportProgress()));
            if (!fetched.IsSuccess)
            {
                _state.Show(fetched, LockFileOffer?.Invoke(fetched));
            }

            if ((await _workflow.ReadPlanAsync()).Plan is { } plan)
            {
                form.Plan = plan;
            }
        }
        finally
        {
            form.IsChecking = false;
        }
    }

    // Reports reach the status bar on the UI context, as clone's do.
    private Progress<GitProgress> ReportProgress() => new(report => _state.Progress = report);

    private static void Sync(DialogViewModel dialog, ForcePushForm form)
    {
        dialog.Tone = form.Plain ? DialogTone.Danger : DialogTone.Warning;
        dialog.Command = form.Command;
        var warning = dialog.Callouts.FirstOrDefault(callout => callout.Text == ForcePushForm.PlainWarning);
        if (form.Plain && warning is null)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Danger, ForcePushForm.PlainWarning));
        }
        else if (!form.Plain && warning is not null)
        {
            dialog.Callouts.Remove(warning);
        }

        dialog.RefreshButtons();
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => OnAvailabilityChanged(sender, EventArgs.Empty);

    private void OnAvailabilityChanged(object? sender, EventArgs e) => RunOnUiContext(() =>
    {
        ShowCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
        Raise(nameof(Label));
    });

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnAvailabilityChanged;
    }
}
