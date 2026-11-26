using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Rebase;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Rebase…" from the toolbar, a sidebar branch row, the palette and a diverged pull's toast: a dialog that previews the
/// rebase (the commits replayed and the first conflict) before anything changes, then runs it through the rebase workflow.
/// </summary>
public sealed class RebaseViewModel : ViewModelBase
{
    private readonly IRebaseWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public RebaseViewModel(IRebaseWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(onto => ShowAsync(onto as string), state.Report, _ => Hint is null);
        _sessions.SnapshotChanged += OnAvailabilityChanged;
        _state.IsBusyChanged += OnAvailabilityChanged;
    }

    /// <summary>Raised after a rebase ran, so the workspace can select the first conflict.</summary>
    public event EventHandler<RebaseRun>? Rebased;

    /// <summary>Parameter: the branch to preselect (a name or full ref), or null.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Offers "Force push…" on the result toast when pushed commits were rewritten. Set by <see cref="FollowUps"/>.</summary>
    public Func<ToastAction?>? ForcePushOffer { get; set; }

    /// <summary>Why rebasing is unavailable now, or null.</summary>
    public string? Hint => _sessions.Current is not { } snapshot
        ? "Open a repository first"
        : _state.IsBusy ? "Another operation is running" : RebaseWorkflow.Refusal(snapshot.Status);

    public string Tooltip => Hint ?? "Replay the current branch's commits onto another branch. You see what it would do before anything changes.";

    /// <summary>The rebased branch's name for labels ("feature", or "detached HEAD (a1b2c3d)").</summary>
    public string Current => _sessions.Current is { } snapshot ? RebaseWorkflow.Current(snapshot.Status.Branch) : "the current branch";

    private async Task ShowAsync(string? onto)
    {
        var branches = await _workflow.SourcesAsync();
        if (branches.Problem is not null || _sessions.Current is not { } opened)
        {
            _state.Show(OperationOutcome.Rejected("Rebase", $"The branches could not be read. {branches.Problem ?? "Open a repository first."}"));
            return;
        }

        var (dialog, form) = Dialog(opened, branches.Branches, onto);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed || !form.CanSubmit || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var run = await _workflow.RebaseAsync(new RebaseIntent(snapshot.Session.Id, snapshot.Revision, form.Request!, form.Preview!, form.Selected!.Name));
        _state.Show(run.Outcome, run.Result is { RewroteUpstreamCommits: true } ? ForcePushOffer?.Invoke() : null);
        Rebased?.Invoke(this, run);
    }

    public (DialogViewModel Dialog, RebaseForm Form) Dialog(RepositorySnapshot snapshot, IReadOnlyList<GitBranch> branches, string? onto = null)
    {
        var status = snapshot.Status;
        var context = new RebaseContext(RebaseWorkflow.Current(status.Branch), status.Files.Count > 0,
            GitRebaseSupport.CanUpdateRefs(snapshot.Session.Executable.Version), RebaseWorkflow.Refusal(status));
        var form = new RebaseForm(context, MergeViewModel.Options(branches, status.Branch), _workflow.PreviewAsync, _state.Report);
        var dialog = new DialogViewModel($"Rebase {context.Current}") { Body = form, Command = form.Command };
        form.SubmitCommand = new RelayCommand(() =>
        {
            if (form.CanSubmit)
            {
                dialog.Close(DialogViewModel.Confirmed);
            }
        });
        form.PropertyChanged += (_, _) => Sync(dialog, form);
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Rebase", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanSubmit);
        form.Preselect(onto ?? (status.Branch is { BehindBy: > 0, Upstream: { } upstream } ? upstream : null));
        Sync(dialog, form);
        return (dialog, form);
    }

    private static void Sync(DialogViewModel dialog, RebaseForm form)
    {
        dialog.Title = form.Selected is { } onto ? $"Rebase {form.Context.Current} onto {onto.Name}" : $"Rebase {form.Context.Current}";
        dialog.Tone = form.IsWarning ? DialogTone.Warning : DialogTone.Info;
        dialog.Command = form.Command;
        dialog.RefreshButtons();
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e) => RunOnUiContext(() =>
    {
        ShowCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
        Raise(nameof(Tooltip));
        Raise(nameof(Current));
    });

    private void OnAvailabilityChanged(object? sender, RepositorySnapshot? snapshot) => OnAvailabilityChanged(sender, EventArgs.Empty);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnAvailabilityChanged;
        _state.IsBusyChanged -= OnAvailabilityChanged;
    }
}
