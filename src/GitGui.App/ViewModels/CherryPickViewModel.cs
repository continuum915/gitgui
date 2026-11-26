using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.CommitActions;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Application.Rebase;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Cherry-pick from a branch…" from a sidebar branch row and the palette: a dialog listing the branch's commits that HEAD
/// lacks, with tick boxes and a conflict preview, then the run through the cherry-pick workflow. <c>-x</c> is remembered.
/// </summary>
public sealed class CherryPickViewModel : ViewModelBase
{
    private const double DialogWidth = 900;
    private const double DialogHeight = 780;

    private readonly ICherryPickWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly IRepositoryPreferencesService _preferences;
    private bool _sourceLine;

    public CherryPickViewModel(ICherryPickWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, IRepositoryPreferencesService preferences)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _preferences = preferences;
        ShowCommand = new AsyncActionCommand(source => ShowAsync(source as string), state.Report, _ => Hint is null);
        _sessions.SnapshotChanged += OnAvailabilityChanged;
        _state.IsBusyChanged += OnAvailabilityChanged;
    }

    /// <summary>Raised after a pick ran, so the workspace can select the first conflict.</summary>
    public event EventHandler<RebaseRun>? Picked;

    /// <summary>Parameter: the branch to preselect (a name or full ref), or null.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Waits between tick changes and the conflict preview; tests make it instant.</summary>
    public Func<TimeSpan, CancellationToken, Task>? PreviewDelay { get; set; }

    /// <summary>Why cherry-picking is unavailable now, or null.</summary>
    public string? Hint => _sessions.Current is not { } snapshot
        ? "Open a repository first"
        : _state.IsBusy ? "Another operation is running" : CherryPickWorkflow.Refusal(snapshot.Status);

    /// <summary>The branch picked onto, for labels ("main", or "detached HEAD (a1b2c3d)").</summary>
    public string Current => _sessions.Current is { } snapshot ? RebaseWorkflow.Current(snapshot.Status.Branch) : "the current branch";

    /// <summary>Takes the saved <c>-x</c> choice without saving it again.</summary>
    public void Apply(bool sourceLine) => _sourceLine = sourceLine;

    private async Task ShowAsync(string? source)
    {
        var branches = await _workflow.SourcesAsync();
        if (branches.Problem is not null || _sessions.Current is not { } opened)
        {
            _state.Show(OperationOutcome.Rejected("Cherry-pick", $"The branches could not be read. {branches.Problem ?? "Open a repository first."}"));
            return;
        }

        var (dialog, form) = Dialog(opened, branches.Branches, source);
        var confirmed = await _overlay.ShowAsync(dialog) == DialogViewModel.Confirmed;
        form.Cancel();
        if (!confirmed || !form.CanSubmit || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var unsaved = await RememberAsync(form.SourceLine);
        var run = await _workflow.CherryPickAsync(new CherryPickIntent(snapshot.Session.Id, snapshot.Revision, form.Request!, form.Candidates!.HeadId, form.Selected!.Name));
        _state.Show(unsaved is null ? run.Outcome : run.Outcome.WithWarnings([unsaved]));
        Picked?.Invoke(this, run);
    }

    public (DialogViewModel Dialog, CherryPickForm Form) Dialog(RepositorySnapshot snapshot, IReadOnlyList<GitBranch> branches, string? source = null)
    {
        var status = snapshot.Status;
        var context = new CherryPickContext(RebaseWorkflow.Current(status.Branch), status.Files.Count > 0,
            CommitActionSupport.CanDropEmpty(snapshot.Session.Executable.Version), CherryPickWorkflow.Refusal(status)) { SourceLine = _sourceLine };
        var form = new CherryPickForm(context, MergeViewModel.Options(branches, status.Branch), _workflow, _state.Report, PreviewDelay);
        var dialog = new DialogViewModel(form.Title) { Body = form, Command = form.Command, Width = DialogWidth, MaxHeight = DialogHeight };
        form.SubmitCommand = new RelayCommand(() =>
        {
            if (form.CanSubmit)
            {
                dialog.Close(DialogViewModel.Confirmed);
            }
        });
        form.PropertyChanged += (_, _) => Sync(dialog, form);
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Cherry-pick", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanSubmit);
        form.Preselect(source);
        Sync(dialog, form);
        return (dialog, form);
    }

    private static void Sync(DialogViewModel dialog, CherryPickForm form)
    {
        dialog.Tone = form.IsWarning ? DialogTone.Warning : DialogTone.Info;
        dialog.Command = form.Command;
        dialog.RefreshButtons();
    }

    /// <summary>Remembers a changed <c>-x</c> choice; returns the save problem, if any, for the pick's toast.</summary>
    private async Task<string?> RememberAsync(bool sourceLine)
    {
        if (sourceLine == _sourceLine)
        {
            return null;
        }

        _sourceLine = sourceLine;
        return (await _preferences.SetCherryPickSourceLineAsync(sourceLine)).Warning;
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e) => RunOnUiContext(() =>
    {
        ShowCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
        Raise(nameof(Current));
    });

    private void OnAvailabilityChanged(object? sender, RepositorySnapshot? snapshot) => OnAvailabilityChanged(sender, EventArgs.Empty);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnAvailabilityChanged;
        _state.IsBusyChanged -= OnAvailabilityChanged;
    }
}
