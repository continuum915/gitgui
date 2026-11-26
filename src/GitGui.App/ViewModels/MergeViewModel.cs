using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Merge;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Merge…" from the toolbar, a sidebar branch row, the palette and a diverged pull's toast: a dialog that previews the
/// merge before anything changes, then runs it through the merge workflow. The mode is remembered.
/// </summary>
public sealed class MergeViewModel : ViewModelBase
{
    private readonly IMergeWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly IRepositoryPreferencesService _preferences;
    private MergeMode _mode;

    public MergeViewModel(IMergeWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, IRepositoryPreferencesService preferences)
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

    /// <summary>Raised after a merge ran, so the workspace can select a conflict or focus the composer.</summary>
    public event EventHandler<MergeRun>? Merged;

    /// <summary>Parameter: the branch to preselect (a name or full ref), or null.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Why merging is unavailable now, or null.</summary>
    public string? Hint => _sessions.Current is not { } snapshot
        ? "Open a repository first"
        : _state.IsBusy ? "Another operation is running" : MergeWorkflow.Refusal(snapshot.Status);

    public string Tooltip => Hint ?? "Merge a branch into the current one. You see what it would do before anything changes.";

    /// <summary>The merged-into branch's name for labels ("main", or "detached HEAD").</summary>
    public string Current => _sessions.Current is { } snapshot ? MergeWorkflow.Current(snapshot.Status.Branch) : "the current branch";

    /// <summary>Takes the saved mode without saving it again.</summary>
    public void Apply(MergeMode mode) => _mode = Enum.IsDefined(mode) ? mode : MergeMode.Default;

    private async Task ShowAsync(string? source)
    {
        var sources = await _workflow.SourcesAsync();
        if (sources.Problem is not null || _sessions.Current is not { } opened)
        {
            _state.Show(OperationOutcome.Rejected("Merge", $"The branches could not be read. {sources.Problem ?? "Open a repository first."}"));
            return;
        }

        var (dialog, form) = Dialog(opened, sources.Branches, source);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed || !form.CanSubmit || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var unsaved = await RememberAsync(form.Mode);
        var run = await _workflow.MergeAsync(new MergeIntent(snapshot.Session.Id, snapshot.Revision, form.Request!, form.Preview!, form.Selected!.Name));
        _state.Show(unsaved is null ? run.Outcome : run.Outcome.WithWarnings([unsaved]));
        Merged?.Invoke(this, run);
    }

    public (DialogViewModel Dialog, MergeForm Form) Dialog(RepositorySnapshot snapshot, IReadOnlyList<GitBranch> branches, string? source = null)
    {
        var status = snapshot.Status;
        var context = new MergeContext(MergeWorkflow.Current(status.Branch), GitVersion.TryParse(snapshot.Session.Executable.Version)?.ToString() ?? snapshot.Session.Executable.Version,
            _workflow.Support, status.Files.Count > 0, MergeWorkflow.Refusal(status));
        var form = new MergeForm(context, Options(branches, status.Branch), _mode, _workflow.PreviewAsync, _state.Report);
        var dialog = new DialogViewModel($"Merge into {context.Current}") { Body = form, Command = form.Command };
        form.SubmitCommand = new RelayCommand(() =>
        {
            if (form.CanSubmit)
            {
                dialog.Close(DialogViewModel.Confirmed);
            }
        });
        form.PropertyChanged += (_, _) => Sync(dialog, form);
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Merge", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanSubmit);
        form.Preselect(source ?? (status.Branch is { BehindBy: > 0, Upstream: { } upstream } ? upstream : null));
        Sync(dialog, form);
        return (dialog, form);
    }

    /// <summary>The upstream first when the branch is behind it, then local branches, then remote branches.</summary>
    public static IReadOnlyList<MergeSourceOption> Options(IReadOnlyList<GitBranch> branches, GitRepositoryBranchStatus current)
    {
        string Detail(GitBranch branch) => branch.Name == current.Upstream
            ? current.BehindBy > 0 ? $"upstream · {MergeMessages.Count(current.BehindBy, "new commit")}" : "upstream"
            : branch.IsRemote ? "remote branch" : "local branch";

        return branches.Where(branch => !branch.IsCurrent && branch.Name != current.Head)
            .OrderByDescending(branch => branch.Name == current.Upstream && current.BehindBy > 0)
            .ThenBy(branch => branch.IsRemote)
            .Select(branch => new MergeSourceOption(branch, Detail(branch)))
            .ToList();
    }

    private static void Sync(DialogViewModel dialog, MergeForm form)
    {
        dialog.Title = form.Selected is { } source ? $"Merge {source.Name} into {form.Context.Current}" : $"Merge into {form.Context.Current}";
        dialog.Tone = form.IsWarning ? DialogTone.Warning : DialogTone.Info;
        dialog.Command = form.Command;
        dialog.RefreshButtons();
    }

    /// <summary>Remembers a changed mode; returns the save problem, if any, for the merge's toast.</summary>
    private async Task<string?> RememberAsync(MergeMode mode)
    {
        if (mode == _mode)
        {
            return null;
        }

        _mode = mode;
        return (await _preferences.SetMergeModeAsync(mode)).Warning;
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
