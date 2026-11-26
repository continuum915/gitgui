using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Gives the main pane the conflict editor for the selected conflicted file and runs its writes.
/// The editor is kept while its file stays selected, so a refresh doesn't reset typing; unsaved work
/// is kept per file as a <see cref="ConflictDraft"/> while the file stays conflicted. A write that finds the file changed
/// on disk asks: Reload (drops this file's unsaved work) or Overwrite.
/// </summary>
public sealed class ConflictEditorHost : ViewModelBase
{
    private const string Reload = "reload";

    private readonly IConflictEditorWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly Dictionary<string, ConflictDraft> _drafts = new(StringComparer.Ordinal);
    private CancellationTokenSource? _loading;
    private ConflictEditorViewModel? _current;
    private bool? _arriving;

    public ConflictEditorHost(IConflictEditorWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, ConflictLayoutViewModel layout)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        Layout = layout;
        Rows = new ConflictRows(workflow);
        NextCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => Navigate(true));
        PreviousCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => Navigate(false));
        _sessions.SnapshotChanged += OnSnapshotChanged;
    }

    /// <summary>Raised after Mark resolved staged a file, so the Changes list can select the next conflict.</summary>
    public event EventHandler? Resolved;

    /// <summary>Raised with the direction when F8 / Shift+F8 ran out of open regions in this file: the Changes list selects the next conflicted file.</summary>
    public event EventHandler<bool>? MoveRequested;

    /// <summary>F8: the next open conflict region, moving on to the next conflicted file after the last.</summary>
    public CommunityToolkit.Mvvm.Input.RelayCommand NextCommand { get; }

    /// <summary>Shift+F8: the previous open conflict region.</summary>
    public CommunityToolkit.Mvvm.Input.RelayCommand PreviousCommand { get; }

    /// <summary>"1/2" and the unsaved dot for each conflicted row in the Changes pane.</summary>
    public ConflictRows Rows { get; }

    public ConflictLayoutViewModel Layout { get; }

    /// <summary>The editor shown now, if any.</summary>
    public ConflictEditorViewModel? Current => _current;

    /// <summary>Paths with picks or edits not written to the file yet.</summary>
    public IReadOnlyCollection<string> UnsavedPaths => _drafts.Keys.Concat(_current is { IsDirty: true } ? [_current.Path] : []).Distinct().ToArray();

    /// <summary>The editor for <paramref name="path"/>: the one already shown, or a new one that starts reading the file.</summary>
    public ConflictEditorViewModel For(string path, ConflictedFileViewModel fallback)
    {
        if (_current?.Path == path)
        {
            return _current;
        }

        Leave();
        var labels = ConflictLabels.From(_sessions.Current?.Status);
        _current = new ConflictEditorViewModel(path, labels, Layout, fallback, new ConflictEditorActions(WriteAsync, TakeSideAsync, _state.Report));
        _current.Changed += OnEditorChanged;
        Background.Run(() => LoadAsync(_current), _state.Report);
        return _current;
    }

    /// <summary>F5 or window focus: a file with no unsaved work is read again, so changes made in another tool show.</summary>
    public void Refresh()
    {
        if (_current is { IsDirty: false } editor)
        {
            Background.Run(() => LoadAsync(editor), _state.Report);
        }
    }

    private void Navigate(bool forward)
    {
        var before = _current;
        if (before?.Navigate(forward) == true)
        {
            return;
        }

        if (_sessions.Current?.Status.Files.Count(file => file.IsUnmerged) <= 1)
        {
            // The only conflicted file: wrap around inside it.
            before?.Navigate(forward, fromEdge: true);
            return;
        }

        _arriving = forward;
        MoveRequested?.Invoke(this, forward);
    }

    private async Task LoadAsync(ConflictEditorViewModel editor, bool useDraft = true)
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        var file = await _workflow.ReadAsync(editor.Path, loading.Token);
        if (file is not null && !loading.IsCancellationRequested && ReferenceEquals(editor, _current))
        {
            RunOnUiContext(() =>
            {
                editor.Load(file, useDraft ? _drafts.GetValueOrDefault(editor.Path) : null);
                OnEditorChanged(editor, EventArgs.Empty);
                if (_arriving is { } forward)
                {
                    _arriving = null;
                    editor.Navigate(forward, fromEdge: true);
                }
            });
        }
    }

    private async Task WriteAsync(ConflictEditorViewModel editor, bool stage)
    {
        if (_sessions.Current is not { } snapshot || editor.File is not { } read)
        {
            return;
        }

        var request = new ConflictWriteRequest(snapshot.Session.Id, snapshot.Revision, editor.Path, stage ? editor.MergedText() : editor.PartialText(), read.Working) { Stage = stage };
        var result = await _workflow.WriteAsync(request);
        if (result.ChangedOnDisk)
        {
            var answer = await _overlay.ShowAsync(StaleDialog(editor.Path));
            if (answer == Reload)
            {
                _drafts.Remove(editor.Path);
                editor.MarkSaved();
                await LoadAsync(editor, useDraft: false);
                return;
            }

            if (answer != DialogViewModel.Confirmed || _sessions.Current is not { } fresh)
            {
                return;
            }

            result = await _workflow.WriteAsync(request with { Revision = fresh.Revision, Overwrite = true });
        }

        _state.Show(result.Outcome);
        if (result.Outcome.IsSuccess)
        {
            Written(editor, stage);
        }
    }

    private void Written(ConflictEditorViewModel editor, bool stage)
    {
        _drafts.Remove(editor.Path);
        editor.MarkSaved();
        if (stage)
        {
            Resolved?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            Background.Run(() => LoadAsync(editor, useDraft: false), _state.Report);
        }
    }

    // A file the editor can't show: take one whole side, after a confirmation that shows the command.
    private async Task TakeSideAsync(ConflictEditorViewModel editor, ConflictSide side)
    {
        if (await _overlay.ShowAsync(ConflictPanelText.TakeSideDialog(editor.Path, side, editor.Labels)) != DialogViewModel.Confirmed
            || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var name = side == ConflictSide.Ours ? editor.Labels.Ours : editor.Labels.Theirs;
        var outcome = await _workflow.TakeSideAsync(new ConflictSideRequest(snapshot.Session.Id, snapshot.Revision, editor.Path, side, name));
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Resolved?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The file changed on disk since the editor read it: never overwritten without asking.</summary>
    public static DialogViewModel StaleDialog(string path)
    {
        var dialog = new DialogViewModel($"{path} changed outside the app since you opened it", DialogTone.Warning);
        dialog.Callouts.Add(new Callout(CalloutKind.Warn,
            "Another program changed the file. Reload shows its current content and drops your unsaved picks in this file. Overwrite replaces it with the editor's result."));
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Reload", Reload);
        dialog.AddButton("Overwrite", DialogViewModel.Confirmed, DialogButtonKind.Danger);
        return dialog;
    }

    // The editor being left keeps its unsaved work as a draft.
    private void Leave()
    {
        _loading?.Cancel();
        if (_current is null)
        {
            return;
        }

        if (_current.Draft() is { } draft)
        {
            _drafts[_current.Path] = draft;
        }

        _current.Changed -= OnEditorChanged;
        _current.Dispose();
        _current = null;
    }

    private void OnEditorChanged(object? sender, EventArgs e)
    {
        if (sender is ConflictEditorViewModel { IsEditor: true } editor)
        {
            Rows.Show(editor.Path, editor.ResolvedCount, editor.Regions.Count, editor.IsDirty);
        }

        Raise(nameof(UnsavedPaths));
    }

    // Drafts only live while their file is conflicted (the operation ended, or the file was resolved elsewhere).
    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot)
    {
        var conflicted = snapshot?.Status.Files.Where(file => file.IsUnmerged).Select(file => file.Path).ToHashSet(StringComparer.Ordinal) ?? [];
        foreach (var path in _drafts.Keys.Where(path => !conflicted.Contains(path)).ToArray())
        {
            _drafts.Remove(path);
        }

        RunOnUiContext(() =>
        {
            Raise(nameof(UnsavedPaths));
            Background.Run(() => Rows.ReadAsync(conflicted, _current?.Path, _drafts.Keys.ToArray()), _state.Report);
        });
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _loading?.Cancel();
        Rows.Cancel();
        _current?.Dispose();
        Layout.Dispose();
    }
}
