using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Remove lock file…" on the toast of a fetch, pull or push that Git refused because a lock file was in its way:
/// a warning naming the file and its age, then the removal and a fresh status. Offered only while
/// the app runs no Git itself.
/// </summary>
public sealed class LockFileViewModel : ViewModelBase
{
    public const string ActionLabel = "Remove lock file…";
    public const string Title = "Remove lock file";

    private readonly ILockFileWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public LockFileViewModel(ILockFileWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        RemoveCommand = new AsyncActionCommand(parameter => RemoveAsync(parameter as string), state.Report, parameter => parameter is string && !_state.IsBusy);
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Asks, then removes the lock file (parameter: its path as Git printed it).</summary>
    public AsyncActionCommand RemoveCommand { get; }

    /// <summary>"Remove lock file…" for a failure that names a lock file; null otherwise.</summary>
    public ToastAction? Offer(OperationOutcome outcome) =>
        outcome.LockPath is { } path ? new ToastAction(ActionLabel, RemoveCommand, path) : null;

    /// <summary>The warning: what the file is for, how old it is, and when removing it is safe.</summary>
    public static DialogViewModel Dialog(LockFileCheck check)
    {
        var dialog = new DialogViewModel(Title, DialogTone.Warning) { Subtitle = $"{check.Shown} · {check.Age}" };
        dialog.Callouts.Add(new Callout(CalloutKind.Warn,
            $"Git creates {check.Shown} while it changes the repository and removes it when it finishes. This one is {check.Age}. " +
            "Remove it only if no other Git program is working in this repository (another Git tool, an editor, a terminal): " +
            "removing a lock that is still in use can damage what that program is writing."));
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Remove", DialogViewModel.Confirmed, DialogButtonKind.Danger);
        return dialog;
    }

    private async Task RemoveAsync(string? lockPath)
    {
        if (lockPath is null)
        {
            return;
        }

        var check = await _workflow.CheckAsync(lockPath);
        if (check.Refusal is { } refusal)
        {
            _state.Show(OperationOutcome.Rejected(LockFileWorkflow.Operation, refusal));
            return;
        }

        if (await _overlay.ShowAsync(Dialog(check)) != DialogViewModel.Confirmed || _sessions.Current is not { } snapshot)
        {
            return;
        }

        _state.Show(await _workflow.RemoveAsync(new LockFileRequest(snapshot.Session.Id, snapshot.Revision, lockPath)));
    }

    private void OnBusyChanged(object? sender, EventArgs e) => RunOnUiContext(RemoveCommand.RaiseCanExecuteChanged);

    protected override void OnDisposed() => _state.IsBusyChanged -= OnBusyChanged;
}
