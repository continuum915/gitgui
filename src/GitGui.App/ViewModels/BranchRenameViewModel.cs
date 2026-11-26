using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Rename a local branch, the current one included: from a sidebar row's menu or, for the
/// current branch, the palette. The request records the branch AND its tip as the user saw them; the workflow re-checks both.
/// </summary>
public sealed class BranchRenameViewModel : ViewModelBase
{
    private readonly IBranchEditWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public BranchRenameViewModel(IBranchEditWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(row => ShowAsync(row as BranchRowViewModel), state.Report, CanShow);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after a branch was renamed, so branch lists reload (renaming another branch does not change the status).</summary>
    public event EventHandler? Renamed;

    /// <summary>Opens the rename dialog. Parameter: a local <see cref="BranchRowViewModel"/>, or null for the current branch.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>The current branch's name for the palette row, or null when there is none to rename.</summary>
    public string? Current => _sessions.Current?.Status.Branch is { IsDetached: false, IsUnborn: false } branch ? branch.Head : null;

    /// <summary>Why the current branch cannot be renamed right now, or null.</summary>
    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy) ?? _sessions.Current!.Status.Branch switch
    {
        { IsDetached: true } => "HEAD is detached: no branch is checked out to rename.",
        { IsUnborn: true } => "This branch has no commits yet. Make a first commit before renaming it.",
        _ => null
    };

    /// <summary>The dialog for <paramref name="branch"/>; confirming closes it with <see cref="DialogViewModel.Confirmed"/>.</summary>
    public static (DialogViewModel Dialog, BranchRenameForm Form) Dialog(GitBranch branch, IReadOnlyCollection<string> others)
    {
        DialogViewModel? dialog = null;
        var form = new BranchRenameForm(branch.Name, others, () => dialog?.Close(DialogViewModel.Confirmed));
        dialog = new DialogViewModel($"Rename branch {branch.Name}", DialogTone.Info)
        {
            Subtitle = $"Tip {branch.ShortTipId}{(branch.TipSubject.Length > 0 ? $" · {branch.TipSubject}" : string.Empty)}",
            Body = form,
            Command = form.Command
        };
        if (branch.Upstream is { } upstream)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info, $"It still tracks {upstream}. Push keeps updating {upstream}; the remote branch is not renamed."));
        }

        if (branch.WorktreePath is { } path)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info, $"The worktree at {path} follows the new name."));
        }

        form.PropertyChanged += (_, _) =>
        {
            dialog.Command = form.Command;
            dialog.RefreshButtons();
        };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Rename", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanRename);
        return (dialog, form);
    }

    private bool CanShow(object? row) => row switch
    {
        null => Hint is null,
        BranchRowViewModel { Branch.IsRemote: false } => !_state.IsBusy && _sessions.Current is { IsStale: false },
        _ => false
    };

    private async Task ShowAsync(BranchRowViewModel? row)
    {
        if (_sessions.Current is not { } snapshot || (row?.Name ?? Current) is not { } name)
        {
            return;
        }

        var branches = await _workflow.ListAsync(snapshot);
        if ((row?.Branch ?? BranchRefusals.Local(branches, name)) is not { } branch)
        {
            _state.Show(OperationOutcome.Rejected("Rename branch", BranchRefusals.Gone(name)));
            return;
        }

        var others = branches.Where(other => !other.IsRemote && other.Name != name).Select(other => other.Name).ToHashSet(StringComparer.Ordinal);
        var (dialog, form) = Dialog(branch, others);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed)
        {
            return;
        }

        var outcome = await _workflow.RenameAsync(new RenameBranchRequest(snapshot.Session.Id, snapshot.Revision, name, branch.TipId, form.NewName));
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Renamed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(() =>
    {
        ShowCommand.RaiseCanExecuteChanged();
        Raise(nameof(Current));
    });

    private void OnBusyChanged(object? sender, EventArgs e) => ShowCommand.RaiseCanExecuteChanged();

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
    }
}

/// <summary>
/// The dialogs that edit a local branch from its row menu and the palette, create one at a History commit, and delete a
/// remote branch on its remote from a REMOTES row, so
/// <see cref="BranchesViewModel"/> keeps one parameter for all of them.
/// </summary>
public sealed record BranchEditDialogs(BranchRenameViewModel Rename, BranchUpstreamViewModel Upstream, BranchDeleteViewModel Delete, BranchCreateAtViewModel CreateAt, RemoteBranchDeleteViewModel RemoteDelete);
