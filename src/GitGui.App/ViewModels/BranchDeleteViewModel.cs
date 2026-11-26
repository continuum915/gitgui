using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Delete intent behind a confirmation dialog (warn, never refuse). The dialog opens in its
/// loading state while the commits only this branch has are read: none gives the plain <c>git branch -d</c> dialog, some
/// give the force delete dialog that lists them with <c>git branch -D</c>. When Git still refuses <c>-d</c>, the warning
/// toast offers "Delete anyway…". The request records the branch AND its tip as the user saw them; if either moved before
/// they confirm, the workflow refuses and nothing is deleted.
/// </summary>
public sealed class BranchDeleteViewModel : ViewModelBase
{
    private readonly IBranchDeleteWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public BranchDeleteViewModel(IBranchDeleteWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        RequestCommand = new AsyncActionCommand(row => RequestAsync(row as BranchRowViewModel), state.Report, CanRequest);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after a branch was deleted, so branch lists reload.</summary>
    public event EventHandler? Deleted;

    /// <summary>Reads what would be lost, asks, then deletes. Parameter: the <see cref="BranchRowViewModel"/> to delete.</summary>
    public AsyncActionCommand RequestCommand { get; }

    private bool CanRequest(object? row) =>
        !_state.IsBusy
        && _sessions.Current is { IsStale: false }
        && row is BranchRowViewModel { IsCurrent: false, Branch: { IsRemote: false, WorktreePath: null } };

    private Task RequestAsync(BranchRowViewModel? row) => row is null ? Task.CompletedTask : AskAsync(row.Branch, forced: false);

    private async Task AskAsync(GitBranch branch, bool forced)
    {
        if (_sessions.Current is not { } opened)
        {
            return;
        }

        var form = new BranchDeleteForm(branch, forced);
        var dialog = BranchDeleteText.Dialog(form);
        using var reading = new CancellationTokenSource();
        var load = LoadAsync(opened, dialog, form, reading.Token);
        var choice = await _overlay.ShowAsync(dialog);
        await reading.CancelAsync();
        await load;
        if (choice != DialogViewModel.Confirmed || form.IsLoading)
        {
            return;
        }

        // Bound to the snapshot the user saw when the dialog opened: if it changed since, the runner refuses.
        var request = form.Request(opened.Session.Id, opened.Revision);
        var result = await _workflow.DeleteAsync(request);
        if (result.Outcome.IsSuccess)
        {
            _state.Show(result.Outcome);
            Deleted?.Invoke(this, EventArgs.Empty);
            return;
        }

        // Git refused the plain delete (usually: not merged into its upstream): offer the force delete dialog for the same tip.
        var anyway = result.GitRefused && !request.Force
            ? new ToastAction(BranchDeleteText.DeleteAnyway, new AsyncActionCommand(_ => AskAsync(branch, forced: true), _state.Report))
            : null;
        _state.Show(result.Outcome, anyway);
    }

    // The read for the dialog; no lock. Closing the dialog cancels it.
    private async Task LoadAsync(RepositorySnapshot snapshot, DialogViewModel dialog, BranchDeleteForm form, CancellationToken token)
    {
        try
        {
            var read = await _workflow.LoadLossAsync(snapshot, form.Name, form.Branch.TipId, token);
            if (!token.IsCancellationRequested)
            {
                RunOnUiContext(() =>
                {
                    form.Finish(read);
                    BranchDeleteText.Apply(dialog, form);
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
