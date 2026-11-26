using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Application.Worktrees;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>Worktree writes started from the sidebar, the repository menu and the palette, each behind its confirmation.</summary>
public sealed class WorktreeActionsViewModel : ViewModelBase
{
    private readonly IWorktreeChangeWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public WorktreeActionsViewModel(IWorktreeChangeWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, WorktreeAddViewModel add)
    {
        Add = add;
        Add.Completed += OnAdded;
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        PruneCommand = new AsyncActionCommand(rows => PruneAsync(rows as IReadOnlyList<WorktreeRow>), state.Report, _ => IsReady);
        RemoveCommand = new AsyncActionCommand(row => RemoveAsync(row as WorktreeRow), state.Report, row => IsReady && row is WorktreeRow { CanRemove: true });
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after a worktree write succeeded, so the lists reload.</summary>
    public event EventHandler? Completed;

    /// <summary>"Add worktree…": the dialog and its command.</summary>
    public WorktreeAddViewModel Add { get; }

    /// <summary>Parameter: the <see cref="WorktreeRow"/> to remove, behind the confirmation its state calls for.</summary>
    public AsyncActionCommand RemoveCommand { get; }

    /// <summary>Parameter: the missing worktree rows, listed in the confirmation.</summary>
    public AsyncActionCommand PruneCommand { get; }

    private bool IsReady => !_state.IsBusy && _sessions.Current is { IsStale: false };

    private async Task PruneAsync(IReadOnlyList<WorktreeRow>? rows)
    {
        if (rows is not { Count: > 0 } || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var dialog = new DialogViewModel("Clean up missing worktrees?")
        {
            Subtitle = "These folders no longer exist. Git still has a record of each one; cleaning up removes the records. Branches are kept.",
            Command = "git worktree prune"
        };
        foreach (var row in rows)
        {
            dialog.Callouts.Add(new Callout(row.IsLocked ? CalloutKind.Info : CalloutKind.Danger,
                row.IsLocked ? $"{row.Path} is locked and is kept. Unlock it in a terminal to clean it up." : row.Path));
        }

        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Clean up", DialogViewModel.Confirmed, DialogButtonKind.Primary);
        if (await _overlay.ShowAsync(dialog) == DialogViewModel.Confirmed)
        {
            Finish(await _workflow.PruneAsync(new PruneWorktreesRequest(snapshot.Session.Id, snapshot.Revision)));
        }
    }

    private async Task RemoveAsync(WorktreeRow? row)
    {
        if (row is null || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var count = row.IsMissing ? null : await _workflow.ChangeCountAsync(row.Path);
        var (dialog, force) = WorktreeRemoveDialog.For(row, count);
        if (await _overlay.ShowAsync(dialog) == DialogViewModel.Confirmed)
        {
            Finish(await _workflow.RemoveAsync(new RemoveWorktreeRequest(snapshot.Session.Id, snapshot.Revision, row.Path, force)));
        }
    }

    private void Finish(OperationOutcome outcome)
    {
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Completed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        PruneCommand.RaiseCanExecuteChanged();
        RemoveCommand.RaiseCanExecuteChanged();
    }

    private void OnAdded(object? sender, EventArgs e) => Completed?.Invoke(this, EventArgs.Empty);

    protected override void OnDisposed()
    {
        _state.IsBusyChanged -= OnBusyChanged;
        Add.Completed -= OnAdded;
        Add.Dispose();
    }
}
