using GitGui.App.Commands;
using GitGui.Application.Sessions;
using GitGui.Application.Worktrees;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Add worktree…" from the sidebar's "+", the repository menu, a branch row ("Check out in a new worktree…") and the palette.
/// The branches come from the branch picker's lists, so held/tracked/taken rules match the picker's.
/// </summary>
public sealed class WorktreeAddViewModel : ViewModelBase
{
    private const int OptionLimit = 8;

    private readonly IWorktreeChangeWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly BranchesViewModel _branches;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public WorktreeAddViewModel(IWorktreeChangeWorkflow workflow, IRepositorySessionService sessions, BranchesViewModel branches, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _branches = branches;
        _state = state;
        _overlay = overlay;
        ShowCommand = new AsyncActionCommand(branch => ShowAsync(branch as string), state.Report, _ => CanStart);
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after a worktree was added.</summary>
    public event EventHandler? Completed;

    /// <summary>Raised before the dialog opens, so a menu can close.</summary>
    public event EventHandler? Showing;

    /// <summary>Parameter: a branch name to preselect, or null.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>The clone's main worktree, set by the worktree list; the default folder goes beside it.</summary>
    public string? MainRoot { get; set; }

    /// <summary>Why "Add worktree…" cannot run now, for the palette.</summary>
    public string? Hint => _sessions.Current is null ? "Open a repository first" : _state.IsBusy ? "Another operation is running" : null;

    private bool CanStart => !_state.IsBusy && _sessions.Current is { IsStale: false };

    private async Task ShowAsync(string? branch)
    {
        Showing?.Invoke(this, EventArgs.Empty);
        await _branches.EnsureLoadedAsync();
        var (dialog, form) = Dialog(branch);
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed || !form.CanSubmit || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var outcome = await _workflow.AddAsync(new AddWorktreeRequest(snapshot.Session.Id, snapshot.Revision, form.Selected!.ToAdd(form.Target.Path), form.OpenIt));
        _state.Show(outcome);
        if (outcome.IsSuccess || outcome.WriteCompleted)
        {
            Completed?.Invoke(this, EventArgs.Empty);
        }
    }

    public (DialogViewModel Dialog, WorktreeAddForm Form) Dialog(string? branch = null)
    {
        DialogViewModel? dialog = null;
        WorktreeAddForm? form = null;
        form = new WorktreeAddForm(MainRoot ?? _sessions.Current?.Session.Root ?? string.Empty, Find, _workflow.InspectTarget, () =>
        {
            if (form?.CanSubmit == true)
            {
                dialog?.Close(DialogViewModel.Confirmed);
            }
        }, _state.Report);
        if (branch is not null)
        {
            form.Filter = branch;
        }

        dialog = new DialogViewModel("Add worktree")
        {
            Subtitle = "Check out a branch in its own folder, beside this one. Each worktree has its own working files; they share commits and branches.",
            Body = form,
            Command = form.Command
        };
        form.PropertyChanged += (_, _) =>
        {
            dialog.Command = form.Command;
            dialog.RefreshButtons();
        };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Add worktree", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanSubmit);
        return (dialog, form);
    }

    /// <summary>Free local branches, then a new branch, then remote branches, then local branches another worktree holds.</summary>
    public IReadOnlyList<WorktreeBranchOption> Find(string filter)
    {
        var root = _sessions.Current?.Session.Root;
        var head = _sessions.Current?.Status.Branch is { IsDetached: false, IsUnborn: false } status ? status.Head : "HEAD";
        var locals = _branches.Local.Where(row => BranchFilterViewModel.Matches(row.Name, filter))
            .Select(row => new WorktreeBranchOption(row.Name, row.IsCurrent ? "checked out here" : row.Branch.WorktreePath is { } path ? $"checked out in {path}" : "local branch",
                WorktreeBranchMode.Existing, row.Name) { HeldBy = row.IsCurrent ? root : row.Branch.WorktreePath })
            .ToArray();
        var remotes = _branches.Remote.Where(row => row.Target is { TrackedBy: null } && BranchFilterViewModel.Matches(row.Name, filter)).Select(RemoteOption);
        var exists = _branches.Local.Any(row => row.Name == filter) || _branches.Remote.Any(row => row.Name == filter || row.Branch.ShortName == filter);
        WorktreeBranchOption[] created = BranchNames.LooksValid(filter) && !exists
            ? [new WorktreeBranchOption($"New branch {filter}", $"from {head}", WorktreeBranchMode.New, filter) { StartPoint = head }]
            : [];
        WorktreeBranchOption[] all = [.. locals.Where(option => option.IsUsable), .. created, .. remotes, .. locals.Where(option => !option.IsUsable)];
        return all.Take(OptionLimit).ToArray();
    }

    // A remote branch becomes a new local branch tracking it; a taken local name gets the "-origin" suggestion, as in the picker.
    private static WorktreeBranchOption RemoteOption(BranchRowViewModel row)
    {
        var local = row.Target!.Taken is null ? row.Target.LocalName : row.Target.SuggestedName;
        return new WorktreeBranchOption(row.Name, $"remote · creates {local}", WorktreeBranchMode.Track, local) { StartPoint = row.Name };
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        ShowCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
    }

    protected override void OnDisposed() => _state.IsBusyChanged -= OnBusyChanged;
}
