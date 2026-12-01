using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Use your edits in all 3 files…" in the operation bar: take one whole side of every conflicted file both sides
/// changed and mark them resolved, after a confirmation naming the files, what is left out, and any unsaved picks.
/// Files one side deleted are left for the user to settle one by one.
/// </summary>
public sealed class ConflictAllFilesViewModel : ViewModelBase
{
    /// <summary>At most this many files are named in the confirmation.</summary>
    public const int FileLimit = 8;

    private readonly IConflictEditorWorkflow _workflow;
    private readonly ConflictEditorHost _editor;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public ConflictAllFilesViewModel(IConflictEditorWorkflow workflow, ConflictEditorHost editor, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _editor = editor;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        UseOursCommand = new AsyncActionCommand(_ => RunAsync(ConflictSide.Ours), state.Report, _ => Hint is null);
        UseTheirsCommand = new AsyncActionCommand(_ => RunAsync(ConflictSide.Theirs), state.Report, _ => Hint is null);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    public AsyncActionCommand UseOursCommand { get; }

    public AsyncActionCommand UseTheirsCommand { get; }

    /// <summary>The sides as the open repository names them.</summary>
    public ConflictLabels Labels => ConflictLabels.From(_sessions.Current?.Status);

    /// <summary>Conflicted files with both sides present.</summary>
    public IReadOnlyList<string> Paths => _sessions.Current is { } snapshot ? ConflictEditorWorkflow.SideTakeable(snapshot.Status) : [];

    public bool IsVisible => Paths.Count > 0;

    public string MenuLabel => "All files…";

    public string UseOursLabel => Label(Labels.Ours);

    public string UseTheirsLabel => Label(Labels.Theirs);

    /// <summary>Why the choices are unavailable right now, or null.</summary>
    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy) ?? (Paths.Count == 0 ? "No conflicted file has both sides to choose from" : null);

    /// <summary>The confirmation: the files, the side kept and the side left out, unsaved picks dropped, and files skipped.</summary>
    public static DialogViewModel Confirmation(GitRepositoryStatus status, ConflictSide side, IReadOnlyCollection<string> unsaved)
    {
        var labels = ConflictLabels.From(status);
        var paths = ConflictEditorWorkflow.SideTakeable(status);
        var (name, full, other) = side == ConflictSide.Ours ? (labels.Ours, labels.OursFull, labels.TheirsFull) : (labels.Theirs, labels.TheirsFull, labels.OursFull);
        var files = paths.Count == 1 ? "the conflicted file" : $"all {paths.Count} conflicted files";
        var flag = side == ConflictSide.Ours ? "--ours" : "--theirs";
        var list = string.Join(" ", paths.Select(Quote));
        var dialog = new DialogViewModel($"Use {name} in {files}?", DialogTone.Danger)
        {
            Subtitle = Named(paths),
            Command = $"git checkout {flag} -- {list}\ngit add -- {list}"
        };
        dialog.Callouts.Add(new Callout(CalloutKind.Danger,
            $"Each file becomes the version from {full} and is marked resolved. The changes to them from {other} are left out, also in the parts that did not conflict."));
        var dropped = unsaved.Where(paths.Contains).ToArray();
        if (dropped.Length > 0)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Warn, $"Unsaved picks in {string.Join(", ", dropped)} are dropped."));
        }

        var skipped = status.Files.Count(file => file.IsUnmerged) - paths.Count;
        if (skipped > 0)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info, skipped == 1
                ? "1 file that one side deleted is left for you to settle on its own."
                : $"{skipped} files that one side deleted are left for you to settle one by one."));
        }

        if (status.Uncommitted is { HasStash: true } uncommitted)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info, $"Your edits stay saved in the stash '{uncommitted.StashMessage}' either way."));
        }

        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton($"Use {name}", DialogViewModel.Confirmed, DialogButtonKind.Danger);
        return dialog;
    }

    private static string Label(string name) => $"Use {name} in all files…";

    private static string Named(IReadOnlyList<string> paths) =>
        string.Join(", ", paths.Take(FileLimit)) + (paths.Count > FileLimit ? $" and {paths.Count - FileLimit} more" : string.Empty);

    private static string Quote(string path) => path.Contains(' ') ? $"\"{path}\"" : path;

    private async Task RunAsync(ConflictSide side)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var paths = ConflictEditorWorkflow.SideTakeable(snapshot.Status);
        if (await _overlay.ShowAsync(Confirmation(snapshot.Status, side, _editor.UnsavedPaths)) != DialogViewModel.Confirmed)
        {
            return;
        }

        var labels = ConflictLabels.From(snapshot.Status);
        var name = side == ConflictSide.Ours ? labels.Ours : labels.Theirs;
        _state.Show(await _workflow.TakeSideForAllAsync(new ConflictSideAllRequest(snapshot.Session.Id, snapshot.Revision, paths, side, name)));
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(() =>
    {
        Raise(string.Empty);
        OnBusyChanged(this, EventArgs.Empty);
    });

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        UseOursCommand.RaiseCanExecuteChanged();
        UseTheirsCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
    }
}
