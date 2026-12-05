using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Stage hunk" / "Unstage hunk" and "Discard hunk" (behind a danger confirmation) on the hunk headers of a Changes diff. After a hunk is applied, the diff of the same file
/// and side scrolls to the hunk that now sits where it was; a hunk that changed meanwhile reloads the diff.
/// </summary>
public sealed class HunkActionsViewModel : ViewModelBase
{
    private readonly IHunkWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private ChangeEntryViewModel? _entry;
    private (string Path, ChangeSection Section, int Index)? _focus;
    private IReadOnlyList<object> _rows = [];
    private DiffWhitespaceViewModel? _whitespace;

    public HunkActionsViewModel(IHunkWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        ApplyCommand = new AsyncActionCommand(row => ApplyAsync((DiffHunkRow)row!, null), state.Report, _ => CanAct);
        DiscardCommand = new AsyncActionCommand(row => ApplyAsync((DiffHunkRow)row!, Confirmation), state.Report, _ => CanAct);
        ClearCommand = new AsyncActionCommand(_ => { Picker.Clear(); return Task.CompletedTask; }, state.Report);
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Asks the diff to read the file again (the hunk was not where the diff showed it).</summary>
    public event EventHandler? ReloadRequested;

    public AsyncActionCommand ApplyCommand { get; }

    /// <summary>Asks, backs up, then reverses the hunk on disk. Parameter: the hunk row.</summary>
    public AsyncActionCommand DiscardCommand { get; }

    /// <summary>Unticks every line. Parameter: ignored.</summary>
    public AsyncActionCommand ClearCommand { get; }

    /// <summary>The ticked lines (within one hunk) that Stage/Unstage/Discard apply instead of the whole hunk.</summary>
    public LinePicker Picker { get; } = new();

    /// <summary>The rows of the diff on screen, to know which hunk was applied; a new set clears the ticked lines.</summary>
    public IReadOnlyList<object> Rows
    {
        get => _rows;
        set
        {
            _rows = value;
            Picker.Reset(value);
        }
    }

    /// <summary>The Changes file the diff shows, or null for History, stashes and conflicts.</summary>
    public ChangeEntryViewModel? Entry
    {
        get => _entry;
        set
        {
            _entry = value;
            OnBusyChanged(this, EventArgs.Empty);
            Raise(nameof(Label));
            Raise(nameof(IsAvailable));
            Raise(nameof(CanDiscard));
        }
    }

    /// <summary>
    /// Settings → Diffs → Ignore whitespace, set by the diff. While it is on, the diff on screen leaves out whitespace changes,
    /// so its hunks don't match the full diff a hunk is staged from: hunk and line actions are off.
    /// </summary>
    public DiffWhitespaceViewModel? Whitespace
    {
        get => _whitespace;
        set
        {
            if (_whitespace is not null)
            {
                _whitespace.PropertyChanged -= OnWhitespaceChanged;
            }

            _whitespace = value;
            if (_whitespace is not null)
            {
                _whitespace.PropertyChanged += OnWhitespaceChanged;
            }

            OnWhitespaceChanged(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(DiffWhitespaceViewModel.IgnoreWhitespace)));
        }
    }

    private bool IgnoresWhitespace => _whitespace?.IgnoreWhitespace == true;

    /// <summary>
    /// "Stage hunk" or "Unstage hunk"; null where hunks cannot be applied one by one (new, deleted, renamed, untracked,
    /// conflicted) or while the diff ignores whitespace.
    /// </summary>
    public string? Label => IgnoresWhitespace ? null : FileLabel;

    /// <summary>This file would offer hunk actions, but they are off because the diff ignores whitespace.</summary>
    public bool IsOffWhileIgnoringWhitespace => IgnoresWhitespace && FileLabel is not null;

    private string? FileLabel => _entry switch
    {
        { State: GitFileState.Modified, OriginalPath: null, IsStagedSide: true } => "Unstage hunk",
        { State: GitFileState.Modified, IsWorkingSide: true } => "Stage hunk",
        _ => null
    };

    public bool IsAvailable => Label is not null;

    /// <summary>Discard hunk is offered on the unstaged side only.</summary>
    public bool CanDiscard => IsAvailable && _entry!.IsWorkingSide;

    private bool CanAct => !_state.IsBusy && _sessions.Current is { IsStale: false };

    /// <summary>Ticks or unticks a + or - line (Shift: the range from the last line clicked), on diffs that offer hunk actions.</summary>
    public void Toggle(DiffLineViewModel line, bool extend)
    {
        if (Label is { } label)
        {
            Picker.Toggle(line, extend, label[..label.IndexOf(' ')]);
        }
    }

    /// <summary>The hunk row to scroll to after an applied hunk, once the same file and side has reloaded; then forgotten.</summary>
    public DiffHunkRow? TakeScrollTarget(IReadOnlyList<object> rows)
    {
        var focus = _focus;
        _focus = null;
        var hunks = rows.OfType<DiffHunkRow>().ToArray();
        return focus is { } wanted && _entry is { } entry && entry.Path == wanted.Path && entry.Section == wanted.Section && hunks.Length > 0
            ? hunks[Math.Min(wanted.Index, hunks.Length - 1)]
            : null;
    }

    /// <summary>The danger confirmation for discarding one hunk: what is lost, that a backup is made, and the commands.</summary>
    public static DialogViewModel Confirmation(string path, DiffHunkRow row)
    {
        var what = row.Picks.HasSelection ? $"{row.Picks.Count} {(row.Picks.Count == 1 ? "line" : "lines")}" : "this hunk";
        var dialog = DialogViewModel.Destructive(
            $"Discard {what} of {path[(path.LastIndexOf('/') + 1)..]}?",
            $"The unstaged {(row.Picks.HasSelection ? "ticked lines" : "lines")} of this hunk ({row.Range}) go back to their staged (or last committed) version. The rest of {path} is kept.",
            $"git stash store -m \"GitGui backup before discarding changes\" $(git stash create)\ngit apply --reverse  # hunk {row.Range} of {path}",
            "Discard hunk",
            path);
        dialog.Callouts.Add(new Callout(CalloutKind.Info, "A backup stash is made first. To get the hunk back, run the git stash apply command shown after discarding."));
        return dialog;
    }

    // confirm: null for stage/unstage; for discard, the dialog that must be confirmed first.
    private async Task ApplyAsync(DiffHunkRow row, Func<string, DiffHunkRow, DialogViewModel>? confirm)
    {
        if (_entry is not { } entry || _sessions.Current is not { } snapshot)
        {
            return;
        }

        if (confirm is not null && await _overlay.ShowAsync(confirm(entry.Path, row)) != DialogViewModel.Confirmed)
        {
            return;
        }

        var action = confirm is not null ? HunkAction.Discard : entry.IsStagedSide ? HunkAction.Unstage : HunkAction.Stage;
        var index = Rows.OfType<DiffHunkRow>().ToList().IndexOf(row);
        _focus = (entry.Path, entry.Section, Math.Max(0, index));
        var outcome = await _workflow.ApplyAsync(
            new HunkRequest(snapshot.Session.Id, snapshot.Revision, new GitHunkRequest(entry.Path, action, row.OldStart, row.Lines) { Selected = Picker.SelectionOf(row) }));
        _state.Show(outcome);
        if (!outcome.IsSuccess)
        {
            _focus = null;
            ReloadRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnWhitespaceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiffWhitespaceViewModel.IgnoreWhitespace))
        {
            Picker.Clear();
            Raise(nameof(Label));
            Raise(nameof(IsAvailable));
            Raise(nameof(CanDiscard));
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        ApplyCommand.RaiseCanExecuteChanged();
        DiscardCommand.RaiseCanExecuteChanged();
    }

    protected override void OnDisposed()
    {
        _state.IsBusyChanged -= OnBusyChanged;
        Whitespace = null;
    }
}
