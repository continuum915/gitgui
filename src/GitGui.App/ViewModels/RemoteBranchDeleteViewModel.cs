using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Delete on origin…" on a sidebar REMOTES row: the danger dialog opens in its
/// loading state while the commits only that remote branch has are read, then names them, the default branch and the command.
/// The push shows its progress in the status bar and can be cancelled. Afterwards the toast offers Stop tracking for a local
/// branch that tracked it, Fetch when someone pushed since the last fetch (the lease refused) or a cancel left it unknown,
/// and Remove lock file… for a lock file in Git's way.
/// </summary>
public sealed class RemoteBranchDeleteViewModel : ViewModelBase
{
    private readonly IRemoteBranchDeleteWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly BranchUpstreamViewModel _upstream;

    public RemoteBranchDeleteViewModel(IRemoteBranchDeleteWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, BranchUpstreamViewModel upstream)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _upstream = upstream;
        RequestCommand = new AsyncActionCommand(branch => AskAsync(branch as GitBranch), state.Report, CanRequest);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after a delete ran (done or cancelled), so branch lists reload.</summary>
    public event EventHandler? Deleted;

    /// <summary>Reads what would be lost, asks, then deletes on the remote. Parameter: the remote-tracking <see cref="GitBranch"/>.</summary>
    public AsyncActionCommand RequestCommand { get; }

    /// <summary>Set by <see cref="FollowUps"/>: fetching, offered when the lease refused or a cancel left the remote unknown.</summary>
    public System.Windows.Input.ICommand? FetchCommand { get; set; }

    /// <summary>Set by <see cref="FollowUps"/>: "Remove lock file…" for a failure that names a lock file, or null.</summary>
    public Func<OperationOutcome, ToastAction?>? LockFileOffer { get; set; }

    private bool CanRequest(object? branch) =>
        !_state.IsBusy && _sessions.Current is { IsStale: false } && branch is GitBranch { IsRemote: true, Remote: not null };

    private async Task AskAsync(GitBranch? branch)
    {
        if (branch is not { IsRemote: true, Remote: not null } || _sessions.Current is not { } opened)
        {
            return;
        }

        var form = new RemoteBranchDeleteForm(branch);
        var dialog = RemoteBranchDeleteText.Dialog(form);
        using var reading = new CancellationTokenSource();
        var load = LoadAsync(opened, dialog, form, reading.Token);
        var choice = await _overlay.ShowAsync(dialog);
        await reading.CancelAsync();
        await load;
        if (choice != DialogViewModel.Confirmed || form.IsLoading)
        {
            return;
        }

        // Bound to the snapshot the user saw when the dialog opened, and leased to the tip it showed.
        var result = await _workflow.DeleteAsync(form.Request(opened.Session.Id, opened.Revision, new Progress<GitProgress>(report => _state.Progress = report)));
        _state.Show(result.Outcome, FollowUp(result));
        if (result.Outcome.Status is OperationStatus.Succeeded or OperationStatus.Cancelled)
        {
            Deleted?.Invoke(this, EventArgs.Empty);
        }
    }

    // Stop tracking after a delete, Fetch after a refused lease or an unknown cancel, else a lock file.
    private ToastAction? FollowUp(RemoteBranchDeleteResult result)
    {
        if (result.Outcome.IsSuccess)
        {
            return result.TrackedBy.Count > 0 ? new ToastAction(RemoteBranchDeleteText.StopTracking, _upstream.ShowCommand, new BranchRowViewModel(result.TrackedBy[0])) : null;
        }

        return (result.Stale || result.Outcome.SuggestsFetch) && FetchCommand is { } fetch
            ? new ToastAction("Fetch", fetch)
            : LockFileOffer?.Invoke(result.Outcome);
    }

    // The read for the dialog; no lock. Closing the dialog cancels it.
    private async Task LoadAsync(RepositorySnapshot snapshot, DialogViewModel dialog, RemoteBranchDeleteForm form, CancellationToken token)
    {
        try
        {
            var read = await _workflow.LoadAsync(snapshot, form.Branch, token);
            if (!token.IsCancellationRequested)
            {
                RunOnUiContext(() =>
                {
                    form.Finish(read);
                    RemoteBranchDeleteText.Apply(dialog, form);
                });
            }
        }
        catch (OperationCanceledException)
        {
            // The dialog closed first; nothing to show.
        }
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(RequestCommand.RaiseCanExecuteChanged);

    private void OnBusyChanged(object? sender, EventArgs e) => RequestCommand.RaiseCanExecuteChanged();

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
    }
}
