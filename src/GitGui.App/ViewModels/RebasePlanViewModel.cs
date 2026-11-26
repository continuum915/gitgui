using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Rebase;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Edit branch commits…" from History, a History row's actions and the palette: the plan editor,
/// then the run through the interactive rebase workflow. Cancel asks first when the plan was edited.
/// </summary>
public sealed class RebasePlanViewModel : ViewModelBase
{
    private const double EditorWidth = 900;
    private const double EditorHeight = 780;

    private readonly IInteractiveRebaseWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public RebasePlanViewModel(IInteractiveRebaseWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(preset => ShowAsync(preset as RebasePlanPreset), state.Report, _ => Hint is null);
        _sessions.SnapshotChanged += OnAvailabilityChanged;
        _state.IsBusyChanged += OnAvailabilityChanged;
    }

    /// <summary>Raised after a plan ran, so the workspace can select the first conflict.</summary>
    public event EventHandler<RebaseRun>? Rewrote;

    /// <summary>Parameter: a <see cref="RebasePlanPreset"/> (a commit to reach and its action), or null for the default range.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Offers "Force push…" on the result toast when pushed commits were rewritten. Set by <see cref="FollowUps"/>.</summary>
    public Func<ToastAction?>? ForcePushOffer { get; set; }

    /// <summary>Waits between plan changes and the preview read; tests make it instant.</summary>
    public Func<TimeSpan, CancellationToken, Task>? PreviewDelay { get; set; }

    /// <summary>The form of the editor that is open, for tests and the view; null when none is.</summary>
    public RebasePlanForm? Form { get; private set; }

    /// <summary>Why editing commits is unavailable now, or null.</summary>
    public string? Hint => _sessions.Current is not { } snapshot
        ? "Open a repository first"
        : _state.IsBusy ? "Another operation is running" : InteractiveRebaseWorkflow.Refusal(snapshot.Status);

    public string Tooltip => Hint ?? "Reorder, reword, squash, fix up, edit or drop this branch's recent commits. You see the plan before anything changes.";

    private async Task ShowAsync(RebasePlanPreset? preset)
    {
        if (_sessions.Current is not { } opened)
        {
            return;
        }

        var status = opened.Status;
        var context = new RebasePlanContext(status.Branch.Head, status.Files.Count > 0,
            GitRebaseSupport.CanUpdateRefs(opened.Session.Executable.Version), InteractiveRebaseWorkflow.Refusal(status), DateTimeOffset.Now);
        var form = Form = new RebasePlanForm(context, _workflow, _state.Report, PreviewDelay);
        var loading = form.LoadAsync(null, preset);
        try
        {
            while (true)
            {
                var result = await _overlay.ShowAsync(Dialog(form));
                if (result == DialogViewModel.Confirmed && form.CanSubmit)
                {
                    await loading;
                    await RunAsync(form);
                    return;
                }

                if (!form.IsEdited || await _overlay.ShowAsync(DiscardDialog()) == DialogViewModel.Confirmed)
                {
                    return;
                }
            }
        }
        finally
        {
            form.Check.Cancel();
            Form = null;
        }
    }

    private async Task RunAsync(RebasePlanForm form)
    {
        if (_sessions.Current is not { } snapshot || form.Plan is not { } plan)
        {
            return;
        }

        var intent = new RebasePlanIntent(snapshot.Session.Id, snapshot.Revision, plan, form.ShowsAutostash && form.AutoStash, form.Context.Branch);
        var run = await _workflow.RunAsync(intent);
        _state.Show(run.Outcome, run.Result is { RewroteUpstreamCommits: true } ? ForcePushOffer?.Invoke() : null);
        Rewrote?.Invoke(this, run);
    }

    public static DialogViewModel Dialog(RebasePlanForm form)
    {
        var dialog = new DialogViewModel(form.Title) { Body = form, Command = form.Command, Width = EditorWidth, MaxHeight = EditorHeight };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Apply", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanSubmit);
        void Sync(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            dialog.Title = form.Title;
            dialog.Tone = form.IsWarning ? DialogTone.Warning : DialogTone.Info;
            dialog.Command = form.Command;
            dialog.RefreshButtons();
        }

        form.PropertyChanged += Sync;
        form.Check.PropertyChanged += Sync;
        dialog.Closed += (_, _) =>
        {
            form.PropertyChanged -= Sync;
            form.Check.PropertyChanged -= Sync;
        };
        return dialog;
    }

    private static DialogViewModel DiscardDialog()
    {
        var dialog = new DialogViewModel("Discard this plan?", DialogTone.Warning);
        dialog.Callouts.Add(new Callout(CalloutKind.Warn, "Your changes to the plan are lost. Nothing in the repository was changed."));
        dialog.AddButton("Keep editing", "cancel");
        dialog.AddButton("Discard plan", DialogViewModel.Confirmed, DialogButtonKind.Danger);
        return dialog;
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e) => RunOnUiContext(() =>
    {
        ShowCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
        Raise(nameof(Tooltip));
    });

    private void OnAvailabilityChanged(object? sender, RepositorySnapshot? snapshot) => OnAvailabilityChanged(sender, EventArgs.Empty);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnAvailabilityChanged;
        _state.IsBusyChanged -= OnAvailabilityChanged;
    }
}
