using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Set, change or stop the upstream of a local branch: from a sidebar
/// row's menu or, for the current branch, the palette. Only existing remote-tracking branches can be chosen; publishing a
/// branch that has none yet stays with Push.
/// </summary>
public sealed class BranchUpstreamViewModel : ViewModelBase
{
    /// <summary>The dialog result of Stop tracking.</summary>
    public const string Stop = "stop";

    private readonly IBranchEditWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public BranchUpstreamViewModel(IBranchEditWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(row => ShowAsync(row as BranchRowViewModel), state.Report, CanShow);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after an upstream was set or stopped, so branch lists reload (another branch's upstream is not in the status).</summary>
    public event EventHandler? Changed;

    /// <summary>Opens the upstream dialog. Parameter: a local <see cref="BranchRowViewModel"/>, or null for the current branch.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>The current branch's name for the palette row, or null when there is none.</summary>
    public string? Current => _sessions.Current?.Status.Branch is { IsDetached: false, IsUnborn: false } branch ? branch.Head : null;

    /// <summary>Why the current branch's upstream cannot be changed right now, or null.</summary>
    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy) ?? _sessions.Current!.Status.Branch switch
    {
        { IsDetached: true } => "HEAD is detached: no branch is checked out to set an upstream for.",
        { IsUnborn: true } => "This branch has no commits yet. Make a first commit, then Push publishes it.",
        _ => null
    };

    /// <summary>
    /// The dialog for <paramref name="branch"/>: closes with <see cref="DialogViewModel.Confirmed"/> to set the form's choice, or
    /// <see cref="Stop"/> to stop tracking.
    /// </summary>
    public static (DialogViewModel Dialog, BranchUpstreamForm Form) Dialog(GitBranch branch, IEnumerable<GitBranch> remoteBranches)
    {
        DialogViewModel? dialog = null;
        var form = new BranchUpstreamForm(branch, remoteBranches, () => dialog?.Close(DialogViewModel.Confirmed));
        dialog = new DialogViewModel($"Upstream of {branch.Name}", DialogTone.Info)
        {
            Subtitle = $"Tip {branch.ShortTipId}{(branch.TipSubject.Length > 0 ? $" · {branch.TipSubject}" : string.Empty)}",
            Body = form,
            Command = form.Command
        };
        if (!form.HasRemoteBranches)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info, "No remote branches yet. Push the branch to publish it."));
        }

        form.PropertyChanged += (_, _) =>
        {
            dialog.Command = form.Command;
            dialog.RefreshButtons();
        };
        dialog.AddButton("Cancel", "cancel");
        if (form.CanStop)
        {
            dialog.AddButton("Stop tracking", Stop);
        }

        dialog.AddButton("Set upstream", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanSet);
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

        // A fresh read: the row may be older than the upstream it shows.
        var branches = await _workflow.ListAsync(snapshot);
        if (BranchRefusals.Local(branches, name) is not { } branch)
        {
            _state.Show(OperationOutcome.Rejected("Set upstream", BranchRefusals.Gone(name)));
            return;
        }

        var (dialog, form) = Dialog(branch, branches);
        var choice = await _overlay.ShowAsync(dialog);
        if (choice is not (DialogViewModel.Confirmed or Stop) || (choice == DialogViewModel.Confirmed && form.Selected is null))
        {
            return;
        }

        var remoteBranch = choice == Stop ? null : form.Selected!.Name;
        var outcome = await _workflow.SetUpstreamAsync(new SetUpstreamRequest(snapshot.Session.Id, snapshot.Revision, name, remoteBranch));
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Changed?.Invoke(this, EventArgs.Empty);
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
