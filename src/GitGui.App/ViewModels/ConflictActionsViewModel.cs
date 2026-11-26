using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// Resolving a conflicted file from the main pane: Mark resolved, which asks first
/// when conflict markers are still in the file, and Keep / Delete for a file one side deleted. Parameter: the file's path.
/// </summary>
public sealed class ConflictActionsViewModel : ViewModelBase
{
    /// <summary>At most this many marker lines are named in the warning.</summary>
    public const int LineLimit = 5;

    private readonly IConflictWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public ConflictActionsViewModel(IConflictWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        MarkResolvedCommand = new AsyncActionCommand(path => MarkResolvedAsync((string)path!), state.Report, path => CanAct(path));
        KeepCommand = new AsyncActionCommand(path => RunAsync((string)path!, ConflictResolution.Keep), state.Report, path => CanAct(path));
        DeleteCommand = new AsyncActionCommand(path => DeleteAsync((string)path!), state.Report, path => CanAct(path));
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after a file was resolved, so the Changes list can select the next conflict.</summary>
    public event EventHandler? Resolved;

    public AsyncActionCommand MarkResolvedCommand { get; }

    public AsyncActionCommand KeepCommand { get; }

    public AsyncActionCommand DeleteCommand { get; }

    /// <summary>The warning shown when the file still has marker lines; it never refuses (warn, don't restrict).</summary>
    public static DialogViewModel MarkersDialog(string path, IReadOnlyList<int> lines)
    {
        var named = string.Join(", ", lines.Take(LineLimit)) + (lines.Count > LineLimit ? $" and {lines.Count - LineLimit} more" : string.Empty);
        var dialog = new DialogViewModel($"{path} still has conflict markers", DialogTone.Warning) { Command = $"git add -- {path}" };
        dialog.Callouts.Add(new Callout(CalloutKind.Warn,
            $"Lines {named} look like conflict markers (<<<<<<<, =======, >>>>>>>). If you mark it resolved now, they are committed as part of the file."));
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Mark resolved anyway", DialogViewModel.Confirmed, DialogButtonKind.Danger);
        return dialog;
    }

    private bool CanAct(object? path) => path is string && !_state.IsBusy && _sessions.Current is { IsStale: false };

    private async Task MarkResolvedAsync(string path)
    {
        var markers = await _workflow.FindMarkersAsync(path);
        if (markers.Count > 0 && await _overlay.ShowAsync(MarkersDialog(path, markers)) != DialogViewModel.Confirmed)
        {
            return;
        }

        await RunAsync(path, ConflictResolution.MarkResolved);
    }

    private async Task DeleteAsync(string path)
    {
        var dialog = DialogViewModel.Destructive($"Delete {path}?", "The file is removed from your working tree and from the merge result.", $"git rm -- {path}", "Delete file");
        if (await _overlay.ShowAsync(dialog) == DialogViewModel.Confirmed)
        {
            await RunAsync(path, ConflictResolution.Delete);
        }
    }

    private async Task RunAsync(string path, ConflictResolution resolution)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var outcome = await _workflow.ResolveAsync(new ConflictRequest(snapshot.Session.Id, snapshot.Revision, path, resolution));
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Resolved?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        MarkResolvedCommand.RaiseCanExecuteChanged();
        KeepCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }

    protected override void OnDisposed() => _state.IsBusyChanged -= OnBusyChanged;
}
