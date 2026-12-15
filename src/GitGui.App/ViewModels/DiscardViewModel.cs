using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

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
    private ChangeSelectionViewModel? _selection;

    public DiscardViewModel(IDiscardWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        RequestCommand = new AsyncActionCommand(entry => RequestAsync((ChangeEntryViewModel)entry!), state.Report, _ => CanRequest);
        DiscardAllCommand = new AsyncActionCommand(_ => DiscardAllAsync(), state.Report, _ => AllHint is null);
        DiscardSelectedCommand = new AsyncActionCommand(_ => RequestAsync(SelectedPaths), state.Report, _ => SelectedHint is null);
        _state.IsBusyChanged += OnBusyChanged;
        _sessions.SnapshotChanged += OnSnapshotChanged;
    }

    /// <summary>Asks for confirmation, then discards the row's unstaged changes. Parameter: the <see cref="ChangeEntryViewModel"/>.</summary>
    public AsyncActionCommand RequestCommand { get; }

    /// <summary>The Changes list menu's Discard: the selected rows' files (a folder gives the files in it), after one confirmation.</summary>
    public AsyncActionCommand DiscardSelectedCommand { get; }

    /// <summary>"Discard changes…", or "Discard changes to 3 files…" when the selection holds several.</summary>
    public string SelectedLabel => SelectedPaths.Count > 1
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Discard changes to {SelectedPaths.Count} files…")
        : "Discard changes…";

    /// <summary>Why the selection can't be discarded right now, or null.</summary>
    public string? SelectedHint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy) ?? SelectionRefusal(_sessions.Current, SelectedPaths);

    public string SelectedTooltip => SelectedHint ?? "Throw away the unstaged changes to the selected files (a backup is saved first)";

    private IReadOnlyList<string> SelectedPaths => _selection?.Paths(ChangeSection.Working) ?? [];

    /// <summary>
    /// Why <paramref name="paths"/> can't be discarded, or null: nothing selected, or an untracked or conflicted file among
    /// them (untracked files have no earlier version to go back to; delete them instead).
    /// </summary>
    public static string? SelectionRefusal(RepositorySnapshot? snapshot, IReadOnlyList<string> paths) =>
        paths.Count == 0 ? "Select changed files first."
        : paths.Any(path => snapshot?.Find(path) is { IsUntracked: true }) ? "Untracked files have no earlier version to go back to. Deselect them to discard the rest."
        : paths.Any(path => snapshot?.Find(path) is not { } file || !DiscardWorkflow.CanDiscard(file)) ? "A selected file has conflicts or no unstaged changes to discard."
        : null;

    /// <summary>Follows the Changes pane's selection (its owner calls this once).</summary>
    public void Attach(ChangeSelectionViewModel selection)
    {
        _selection = selection;
        selection.PropertyChanged += OnSelectionChanged;
    }

    /// <summary>Discard all changes…: asks, with the untracked-files tick, then backs everything up and resets to HEAD.</summary>
    public AsyncActionCommand DiscardAllCommand { get; }

    /// <summary>Why Discard all is unavailable right now, or null. Untracked files count: the dialog can delete them.</summary>
    public string? AllHint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy)
        ?? DiscardWorkflow.AllRefusal(_sessions.Current!.Status, includeUntracked: true);

    public string AllTooltip => AllHint ?? "Throw away every change, conflicts included, and go back to the last commit (a backup is saved first)";

    /// <summary>The Discard all confirmation: what goes, the untracked tick, the backup, and a restored stash Git kept.</summary>
    public static (DialogViewModel Dialog, DiscardAllForm Form) AllConfirmation(GitRepositoryStatus status)
    {
        var form = new DiscardAllForm(status.Files.Count(file => file.IsUntracked));
        var tracked = status.Files.Count(file => !file.IsUntracked);
        var conflicted = status.Files.Count(file => file.IsUnmerged);
        var head = status.Branch.HeadId is { Length: >= 7 } id ? id[..7] : "its last commit";
        var where = status.Branch.IsDetached ? $"HEAD stays at {head}" : $"{status.Branch.Head} stays at {head}";
        var dialog = new DialogViewModel("Discard all changes?", DialogTone.Danger)
        {
            Subtitle = $"Every file goes back to the last commit. {where}; no commits are lost.",
            Command = form.Command,
            Body = form
        };
        dialog.Callouts.Add(new Callout(CalloutKind.Danger, Loss(tracked, conflicted)));
        dialog.Callouts.Add(new Callout(CalloutKind.Info, "A backup stash is made first. To get everything back, run the git stash apply command shown afterwards."));
        if (status.Uncommitted is { HasStash: true } uncommitted)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info,
                $"The conflicts came from restoring a stash, and Git kept it: '{uncommitted.StashMessage}' is still in STASHES after this."));
        }

        form.PropertyChanged += (_, _) => dialog.Command = form.Command;
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Discard all changes", DialogViewModel.Confirmed, DialogButtonKind.Danger);
        return (dialog, form);
    }

    private static string Loss(int tracked, int conflicted)
    {
        if (tracked == 0)
        {
            return "No tracked file has changed. Tick the box to delete the untracked files.";
        }

        var files = tracked == 1 ? "1 changed file goes" : $"{tracked} changed files go";
        var loss = $"{files} back to the last commit, staged or not.";
        return conflicted switch
        {
            0 => loss,
            1 => loss + " The conflicted file loses its conflict and any resolution you made.",
            _ => loss + $" The {conflicted} conflicted files lose their conflicts and any resolutions you made."
        };
    }

    private async Task DiscardAllAsync()
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var (dialog, form) = AllConfirmation(snapshot.Status);
        if (await _overlay.ShowAsync(dialog) == DialogViewModel.Confirmed)
        {
            _state.Show(await _workflow.DiscardAllAsync(new DiscardAllRequest(snapshot.Session.Id, snapshot.Revision, form.IncludeUntracked)));
        }
    }

    private bool CanRequest => !_state.IsBusy && _sessions.Current is { IsStale: false };

    /// <summary>The confirmation for one file: what is lost, that a backup is made, and the commands that run.</summary>
    public static DialogViewModel Confirmation(string path) => Confirmation([path]);

    /// <summary>The confirmation for one or more files: the files, what is lost, the backup, and the commands that run.</summary>
    public static DialogViewModel Confirmation(IReadOnlyList<string> paths)
    {
        var one = paths is [var only] ? only : null;
        var shown = paths.Take(8).Select(path => $"• {path}").Append(paths.Count > 8 ? $"and {paths.Count - 8} more" : null).OfType<string>();
        var dialog = DialogViewModel.Destructive(
            one is null ? $"Discard changes to {paths.Count} files?" : $"Discard changes to {one[(one.LastIndexOf('/') + 1)..]}?",
            one is null
                ? "Your unstaged changes to these files are thrown away and each goes back to its staged (or last committed) version."
                : $"Your unstaged changes to {one} are thrown away and the file goes back to its staged (or last committed) version.",
            $"git stash store -m \"GitGui backup before discarding changes\" $(git stash create)\ngit restore -- {string.Join(' ', paths)}",
            "Discard changes",
            one ?? string.Join('\n', shown));
        dialog.Callouts.Add(new Callout(CalloutKind.Info, "A backup stash is made first. To get the changes back, run the git stash apply command shown after discarding."));
        return dialog;
    }

    private Task RequestAsync(ChangeEntryViewModel entry) => RequestAsync([entry.Path]);

    private async Task RequestAsync(IReadOnlyList<string> paths)
    {
        if (_sessions.Current is not { } snapshot || paths.Count == 0)
        {
            return;
        }

        var request = new DiscardRequest(snapshot.Session.Id, snapshot.Revision, paths);
        if (await _overlay.ShowAsync(Confirmation(paths)) == DialogViewModel.Confirmed)
        {
            _state.Show(await _workflow.DiscardAsync(request));
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e) => Refresh();

    private void OnSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Refresh();

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(Refresh);

    private void Refresh()
    {
        RequestCommand.RaiseCanExecuteChanged();
        DiscardAllCommand.RaiseCanExecuteChanged();
        DiscardSelectedCommand.RaiseCanExecuteChanged();
        Raise(nameof(SelectedLabel));
        Raise(nameof(SelectedHint));
        Raise(nameof(SelectedTooltip));
        Raise(nameof(AllHint));
        Raise(nameof(AllTooltip));
    }

    protected override void OnDisposed()
    {
        _state.IsBusyChanged -= OnBusyChanged;
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        if (_selection is not null)
        {
            _selection.PropertyChanged -= OnSelectionChanged;
        }
    }
}
