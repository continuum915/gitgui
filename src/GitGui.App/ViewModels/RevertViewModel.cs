using GitGui.App.Commands;
using GitGui.Application.CommitActions;
using GitGui.Application.Operations;
using GitGui.Application.Rebase;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Revert…" from a History row and the palette: a confirmation that shows what the new commit undoes and whether it
/// would conflict, then the run through the revert workflow.
/// </summary>
public sealed class RevertViewModel : ViewModelBase
{
    private const double DialogWidth = 600;
    private const double DialogHeight = 720;

    private readonly IRevertWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public RevertViewModel(IRevertWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(id => ShowAsync((string)id!), state.Report, id => id is string && Hint is null);
        _sessions.SnapshotChanged += OnAvailabilityChanged;
        _state.IsBusyChanged += OnAvailabilityChanged;
    }

    /// <summary>Raised after a revert ran, so the workspace can select the first conflict.</summary>
    public event EventHandler<RebaseRun>? Reverted;

    /// <summary>Parameter: the full id of the commit to revert.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Why reverting is unavailable now, or null.</summary>
    public string? Hint => _sessions.Current is not { } snapshot
        ? "Open a repository first"
        : _state.IsBusy ? "Another operation is running" : RevertWorkflow.Refusal(snapshot.Status);

    private async Task ShowAsync(string commitId)
    {
        var read = await _workflow.PreviewAsync(commitId);
        if (read.Preview is null || _sessions.Current is not { } opened)
        {
            _state.Show(OperationOutcome.Rejected("Revert", $"The commit could not be read. {read.Problem ?? "Open a repository first."}") with { Details = read.Details });
            return;
        }

        var (dialog, form) = Dialog(opened, read);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var run = await _workflow.RevertAsync(new RevertIntent(snapshot.Session.Id, snapshot.Revision, form.Request, form.Preview.HeadId));
        _state.Show(run.Outcome);
        Reverted?.Invoke(this, run);
    }

    /// <summary>The confirmation for <paramref name="read"/> (Neutral; Warning when the revert would conflict).</summary>
    public static (DialogViewModel Dialog, RevertForm Form) Dialog(RepositorySnapshot snapshot, RevertRead read)
    {
        var form = new RevertForm(read.Preview!, read.Files, RebaseWorkflow.Current(snapshot.Status.Branch), snapshot.Status.Files.Count > 0);
        var tone = form.HasConflict ? DialogTone.Warning : DialogTone.Info;
        var dialog = new DialogViewModel(form.Title, tone) { Body = form, Command = form.Command, Width = DialogWidth, MaxHeight = DialogHeight };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Revert", DialogViewModel.Confirmed, DialogButtonKind.Primary);
        return (dialog, form);
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e) => RunOnUiContext(() =>
    {
        ShowCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
    });

    private void OnAvailabilityChanged(object? sender, RepositorySnapshot? snapshot) => OnAvailabilityChanged(sender, EventArgs.Empty);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnAvailabilityChanged;
        _state.IsBusyChanged -= OnAvailabilityChanged;
    }
}
