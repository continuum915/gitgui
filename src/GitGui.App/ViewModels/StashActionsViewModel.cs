using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Application.Stashes;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Intents that change stashes: save (the toolbar Stash button, behind a small dialog), restore (pop, or apply and
/// keep) and drop (behind a warning). Each request is bound to the session and snapshot revision the user acted on, and
/// restore and drop also to the stash's commit; the workflow re-checks everything against the disk.
/// </summary>
public sealed class StashActionsViewModel : ViewModelBase
{
    private readonly IStashChangeWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public StashActionsViewModel(IStashChangeWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        SaveCommand = new AsyncActionCommand(_ => SaveAsync(), state.Report, _ => SaveHint is null);
        PopCommand = new AsyncActionCommand(stash => ChangeAsync(stash, _workflow.PopAsync), state.Report, CanChange);
        ApplyCommand = new AsyncActionCommand(stash => ChangeAsync(stash, _workflow.ApplyAsync), state.Report, CanChange);
        DropCommand = new AsyncActionCommand(stash => DropAsync(stash as GitStash), state.Report, CanChange);
        _state.IsBusyChanged += OnAvailabilityChanged;
        _sessions.SnapshotChanged += OnSnapshotChanged;
    }

    /// <summary>
    /// Raised after every save, restore or drop that ran, so the list reloads: a drop does not change the snapshot, and
    /// a refusal may mean the list changed under the user.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Opens the save dialog; confirming stashes the working changes.</summary>
    public AsyncActionCommand SaveCommand { get; }

    /// <summary>Restores the stash and removes it. Parameter: the <see cref="GitStash"/>.</summary>
    public AsyncActionCommand PopCommand { get; }

    /// <summary>Restores the stash and keeps it. Parameter: the <see cref="GitStash"/>.</summary>
    public AsyncActionCommand ApplyCommand { get; }

    /// <summary>Asks for confirmation, then deletes the stash. Parameter: the <see cref="GitStash"/>.</summary>
    public AsyncActionCommand DropCommand { get; }

    /// <summary>Why saving is unavailable right now, or null when it is available.</summary>
    public string? SaveHint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy)
        ?? StashChangeWorkflow.SaveRefusal(_sessions.Current!.Status, includeUntracked: true);

    public string SaveTooltip => SaveHint ?? "Put your changes away as a stash and leave a clean working tree";

    /// <summary>Why restoring or dropping is unavailable right now, or null when it is available.</summary>
    public string? ChangeHint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy);

    /// <summary>The save dialog for the current changes; confirming closes it with <see cref="DialogViewModel.Confirmed"/>.</summary>
    public static (DialogViewModel Dialog, StashSaveForm Form) SaveDialog(RepositorySnapshot snapshot)
    {
        DialogViewModel? dialog = null;
        var status = snapshot.Status;
        var form = new StashSaveForm(status.Branch.Head, status.Files.Count(file => file.IsUntracked), () => dialog?.Close(DialogViewModel.Confirmed));
        dialog = new DialogViewModel("Stash changes", DialogTone.Info)
        {
            Subtitle = "Your changes are saved as a stash and the working tree goes back to the last commit. Restore them from STASHES in the sidebar.",
            Body = form,
            Command = form.Command
        };
        form.PropertyChanged += (_, _) => dialog.Command = form.Command;
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Stash", DialogViewModel.Confirmed, DialogButtonKind.Primary);
        return (dialog, form);
    }

    /// <summary>What dropping loses, the exact command, and how to get the stash back.</summary>
    public static DialogViewModel DropConfirmation(GitStash stash)
    {
        var dialog = DialogViewModel.Destructive(
            $"Drop stash {stash.Message}?",
            "The stash is removed from the list, and the changes saved in it go with it. Your working tree is not touched.",
            $"git stash drop {stash.Ref}",
            "Drop stash",
            $"{stash.Ref} · {stash.ShortId}{(stash.Branch is { } branch ? $" · on {branch}" : string.Empty)}");
        dialog.Callouts.Add(new Callout(CalloutKind.Info, $"To get it back afterwards: {StashChangeWorkflow.RestoreCommand(stash)}"));
        return dialog;
    }

    private bool CanChange(object? stash) => stash is GitStash && ChangeHint is null;

    private async Task ChangeAsync(object? parameter, Func<StashRequest, CancellationToken, Task<OperationOutcome>> change)
    {
        if (parameter is GitStash stash && _sessions.Current is { } snapshot)
        {
            Finish(await change(new StashRequest(snapshot.Session.Id, snapshot.Revision, stash), CancellationToken.None));
        }
    }

    private async Task DropAsync(GitStash? stash)
    {
        if (stash is null || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var request = new StashRequest(snapshot.Session.Id, snapshot.Revision, stash);
        if (await _overlay.ShowAsync(DropConfirmation(stash)) == DialogViewModel.Confirmed)
        {
            Finish(await _workflow.DropAsync(request));
        }
    }

    private async Task SaveAsync()
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var (dialog, form) = SaveDialog(snapshot);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed)
        {
            return;
        }

        var message = string.IsNullOrWhiteSpace(form.Message) ? null : form.Message.Trim();
        Finish(await _workflow.SaveAsync(new SaveStashRequest(snapshot.Session.Id, snapshot.Revision, message, form.IncludeUntracked)));
    }

    private void Finish(OperationOutcome outcome)
    {
        _state.Show(outcome);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(() => OnAvailabilityChanged(this, EventArgs.Empty));

    private void OnAvailabilityChanged(object? sender, EventArgs e)
    {
        SaveCommand.RaiseCanExecuteChanged();
        PopCommand.RaiseCanExecuteChanged();
        ApplyCommand.RaiseCanExecuteChanged();
        DropCommand.RaiseCanExecuteChanged();
        Raise(nameof(SaveHint));
        Raise(nameof(SaveTooltip));
        Raise(nameof(ChangeHint));
    }

    protected override void OnDisposed()
    {
        _state.IsBusyChanged -= OnAvailabilityChanged;
        _sessions.SnapshotChanged -= OnSnapshotChanged;
    }
}
