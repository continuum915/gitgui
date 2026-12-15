using GitGui.App.Commands;
using GitGui.Application.Branches;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Create a branch at any commit from History's row menu or the palette.
/// Works from a detached HEAD, the usual "save this detached commit" case.
/// </summary>
public sealed class BranchCreateAtViewModel : ViewModelBase
{
    private readonly IBranchCreateAtWorkflow _workflow;
    private readonly IBranchEditWorkflow _reads;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public BranchCreateAtViewModel(IBranchCreateAtWorkflow workflow, IBranchEditWorkflow reads, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _reads = reads;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(commit => ShowAsync((GitCommitSummary)commit!), state.Report, commit => commit is GitCommitSummary && Hint is null);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after a branch was created, so branch lists reload (creating without switching does not change the status).</summary>
    public event EventHandler? Created;

    /// <summary>Opens the dialog. Parameter: the History row's <see cref="GitCommitSummary"/>, with its refs.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Why no branch can be created right now (no repository, busy, stale), or null.</summary>
    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy);

    /// <summary>The dialog for <paramref name="commit"/>; confirming closes it with <see cref="DialogViewModel.Confirmed"/>.</summary>
    public static (DialogViewModel Dialog, BranchCreateAtForm Form) Dialog(GitCommitSummary commit, IReadOnlyCollection<string> taken)
    {
        DialogViewModel? dialog = null;
        var form = new BranchCreateAtForm(commit, taken, () => dialog?.Close(DialogViewModel.Confirmed));
        dialog = new DialogViewModel($"Create branch at {commit.ShortId}", DialogTone.Info)
        {
            Subtitle = commit.Subject,
            Body = form,
            Command = form.Command
        };
        form.PropertyChanged += (_, _) =>
        {
            dialog.Command = form.Command;
            dialog.RefreshButtons();
        };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Create branch", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanCreate);
        return (dialog, form);
    }

    /// <summary>What switching to the new branch does when local changes block it; set by the shell (null: Git decides).</summary>
    public SwitchStashViewModel? SwitchStash { get; set; }

    private async Task ShowAsync(GitCommitSummary commit)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var branches = await _reads.ListAsync(snapshot);
        var taken = branches.Where(branch => !branch.IsRemote).Select(branch => branch.Name).ToHashSet(StringComparer.Ordinal);
        var (dialog, form) = Dialog(commit, taken);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed)
        {
            return;
        }

        var stash = form.SwitchToIt && SwitchStash is { } guard ? await guard.DecideAsync(snapshot.Status.Files, await _workflow.BlockersAsync(snapshot, commit.Id), form.NewName.Trim()) : SwitchStashChoice.None;
        if (stash is not { } choice)
        {
            return;
        }

        var request = new CreateBranchAtRequest(snapshot.Session.Id, snapshot.Revision, form.NewName, commit.Id, form.Start) { Track = form.Tracks, SwitchToIt = form.SwitchToIt, Stash = choice };
        var outcome = await _workflow.CreateAtAsync(request);
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Created?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(Refresh);

    private void OnBusyChanged(object? sender, EventArgs e) => RunOnUiContext(Refresh);

    private void Refresh()
    {
        ShowCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
    }
}
