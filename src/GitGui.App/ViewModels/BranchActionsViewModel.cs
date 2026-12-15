using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// Intents that change branches: switch, create, and check out a remote branch (delete has its own view model). Each is bound to the session and
/// snapshot revision current when the user acts; the workflow re-checks everything against the disk.
/// </summary>
public sealed class BranchActionsViewModel : ViewModelBase
{
    private readonly IBranchChangeWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private string _newName = string.Empty;
    private bool _switchToNew = true;

    public BranchActionsViewModel(IBranchChangeWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, BranchDialogs dialogs)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        (Merge, Rebase, EditCommits, CherryPick, SwitchStash) = (dialogs.Merge, dialogs.Rebase, dialogs.EditCommits, dialogs.CherryPick, dialogs.SwitchStash);
        SwitchCommand = new AsyncActionCommand(row => SwitchAsync(row as BranchRowViewModel), state.Report, CanSwitch);
        CreateCommand = new AsyncActionCommand(_ => CreateAsync(), state.Report, _ => CanCreate);
        CheckOutRemoteCommand = new AsyncActionCommand(target => CheckOutRemoteAsync(target as RemoteCheckoutTarget), state.Report, target => target is RemoteCheckoutTarget && IsReady);
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Merging another branch into the current one (its own dialog).</summary>
    public MergeViewModel Merge { get; }

    /// <summary>Rebasing the current branch onto another one (its own dialog).</summary>
    public RebaseViewModel Rebase { get; }

    /// <summary>Editing the current branch's recent commits: the interactive rebase plan editor (its own dialog).</summary>
    public RebasePlanViewModel EditCommits { get; }

    /// <summary>Cherry-picking commits from another branch onto the current one (its own dialog).</summary>
    public CherryPickViewModel CherryPick { get; }

    /// <summary>What a switch does when local changes block it (the dialog, or Settings' without asking).</summary>
    public SwitchStashViewModel SwitchStash { get; }

    /// <summary>Raised after a change succeeded, so the picker can close.</summary>
    public event EventHandler? Completed;

    /// <summary>Parameter: the <see cref="BranchRowViewModel"/> to switch to.</summary>
    public AsyncActionCommand SwitchCommand { get; }

    public AsyncActionCommand CreateCommand { get; }

    /// <summary>Parameter: the <see cref="RemoteCheckoutTarget"/> of a remote branch row.</summary>
    public AsyncActionCommand CheckOutRemoteCommand { get; }

    /// <summary>The name typed for a new branch.</summary>
    public string NewBranchName
    {
        get => _newName;
        set
        {
            if (SetField(ref _newName, value))
            {
                CreateCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool SwitchToNew
    {
        get => _switchToNew;
        set => SetField(ref _switchToNew, value);
    }

    private bool IsReady => !_state.IsBusy && _sessions.Current is { IsStale: false };

    private bool CanCreate => IsReady && !string.IsNullOrWhiteSpace(_newName);

    private bool CanSwitch(object? row) =>
        IsReady
        && row is BranchRowViewModel { IsCurrent: false, Branch: { IsRemote: false, WorktreePath: null } };

    private async Task SwitchAsync(BranchRowViewModel? row)
    {
        if (row is null || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var stash = await SwitchStash.DecideAsync(snapshot.Status.Files, await _workflow.BlockersAsync(snapshot, row.Name), row.Name);
        if (stash is { } choice)
        {
            Finish(await _workflow.SwitchAsync(new SwitchBranchRequest(snapshot.Session.Id, snapshot.Revision, row.Name) { Stash = choice }));
        }
    }

    private async Task CreateAsync()
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var request = new CreateBranchRequest(snapshot.Session.Id, snapshot.Revision, _newName.Trim(), _switchToNew);
        if (Finish(await _workflow.CreateAsync(request)))
        {
            _newName = string.Empty;
            Raise(nameof(NewBranchName));
            CreateCommand.RaiseCanExecuteChanged();
        }
    }

    private async Task CheckOutRemoteAsync(RemoteCheckoutTarget? target)
    {
        if (target is null || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var name = target.LocalName;
        if (target.Taken is not null)
        {
            var (dialog, form) = NameDialog(target);
            if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed)
            {
                return;
            }

            name = form.Name.Trim();
        }

        var stash = await SwitchStash.DecideAsync(snapshot.Status.Files, await _workflow.RemoteBlockersAsync(snapshot, target.Remote.Name), name);
        if (stash is { } choice)
        {
            Finish(await _workflow.CheckOutRemoteAsync(new CheckOutRemoteRequest(snapshot.Session.Id, snapshot.Revision, target.Remote.Name, name) { Stash = choice }));
        }
    }

    /// <summary>Asks for another local name when the obvious one is taken.</summary>
    public static (DialogViewModel Dialog, RemoteCheckoutForm Form) NameDialog(RemoteCheckoutTarget target)
    {
        DialogViewModel? dialog = null;
        var form = new RemoteCheckoutForm(target.SuggestedName, () => dialog?.Close(DialogViewModel.Confirmed));
        var tracks = target.Taken?.Upstream is { } upstream ? $"tracks {upstream}" : "tracks nothing";
        dialog = new DialogViewModel($"Check out {target.Remote.Name}", DialogTone.Info)
        {
            Subtitle = $"A local branch named {target.LocalName} already exists and {tracks}. It is left as it is. Choose a name for the new branch; it will track {target.Remote.Name}.",
            Body = form,
            Command = target.Command(form.Name)
        };
        form.PropertyChanged += (_, _) => dialog.Command = target.Command(form.Name.Trim());
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Check out", DialogViewModel.Confirmed, DialogButtonKind.Primary);
        return (dialog, form);
    }

    private bool Finish(OperationOutcome outcome)
    {
        // Git refusing (say, local changes it would overwrite) changed nothing: a warning, with Git's reason in Details.
        if (outcome is { Status: OperationStatus.Failed, WriteCompleted: false })
        {
            outcome = outcome with { Status = OperationStatus.Rejected };
        }

        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Completed?.Invoke(this, EventArgs.Empty);
        }

        return outcome.IsSuccess;
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        SwitchCommand.RaiseCanExecuteChanged();
        CreateCommand.RaiseCanExecuteChanged();
        CheckOutRemoteCommand.RaiseCanExecuteChanged();
    }

    protected override void OnDisposed()
    {
        _state.IsBusyChanged -= OnBusyChanged;
        Merge.Dispose();
        Rebase.Dispose();
        EditCommits.Dispose();
        CherryPick.Dispose();
        SwitchStash.Dispose();
    }
}

/// <summary>
/// The dialogs that rewrite the current branch: merge and rebase onto another branch, editing its own commits, and
/// cherry-picking from another branch; and the one a switch shows when local changes are in the way.
/// </summary>
public sealed record BranchDialogs(MergeViewModel Merge, RebaseViewModel Rebase, RebasePlanViewModel EditCommits, CherryPickViewModel CherryPick, SwitchStashViewModel SwitchStash);
