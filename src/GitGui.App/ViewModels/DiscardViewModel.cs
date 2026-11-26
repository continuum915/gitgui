using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// Discard intent behind a confirmation dialog (warn, never refuse). The request is bound to the
/// snapshot the user was looking at when they asked; if the files change before they confirm, the workflow refuses
/// it and nothing is discarded, so a confirmation never applies to something new.
/// </summary>
public sealed class DiscardViewModel : ViewModelBase
{
    private readonly IDiscardWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public DiscardViewModel(IDiscardWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        RequestCommand = new AsyncActionCommand(entry => RequestAsync((ChangeEntryViewModel)entry!), state.Report, _ => CanRequest);
        _state.IsBusyChanged += OnBusyChanged;
        _sessions.SnapshotChanged += OnSnapshotChanged;
    }

    /// <summary>Asks for confirmation, then discards the row's unstaged changes. Parameter: the <see cref="ChangeEntryViewModel"/>.</summary>
    public AsyncActionCommand RequestCommand { get; }

    private bool CanRequest => !_state.IsBusy && _sessions.Current is { IsStale: false };

    /// <summary>The confirmation for one file: what is lost, that a backup is made, and the commands that run.</summary>
    public static DialogViewModel Confirmation(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var dialog = DialogViewModel.Destructive(
            $"Discard changes to {name}?",
            $"Your unstaged changes to {path} are thrown away and the file goes back to its staged (or last committed) version.",
            $"git stash store -m \"GitGui backup before discarding changes\" $(git stash create)\ngit restore -- {path}",
            "Discard changes",
            path);
        dialog.Callouts.Add(new Callout(CalloutKind.Info, "A backup stash is made first. To get the changes back, run the git stash apply command shown after discarding."));
        return dialog;
    }

    private async Task RequestAsync(ChangeEntryViewModel entry)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var request = new DiscardRequest(snapshot.Session.Id, snapshot.Revision, entry.Path);
        if (await _overlay.ShowAsync(Confirmation(entry.Path)) == DialogViewModel.Confirmed)
        {
            _state.Show(await _workflow.DiscardAsync(request));
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e) => RequestCommand.RaiseCanExecuteChanged();

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(RequestCommand.RaiseCanExecuteChanged);

    protected override void OnDisposed()
    {
        _state.IsBusyChanged -= OnBusyChanged;
        _sessions.SnapshotChanged -= OnSnapshotChanged;
    }
}
