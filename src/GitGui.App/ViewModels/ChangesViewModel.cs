using System.Windows.Input;
using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// Working-tree, staged, and conflict lists; <see cref="Selection"/> holds the selected row and <see cref="Staging"/>
/// stages and unstages. <see cref="WorkingList"/> and <see cref="StagedList"/> apply the filter and the tree view
/// (<see cref="Options"/>); conflicts are never filtered.
/// </summary>
public sealed class ChangesViewModel : ViewModelBase
{
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private RepositorySnapshot? _snapshot;
    private ChangeListView _workingList = ChangeListView.Empty(ChangeSection.Working);
    private ChangeListView _stagedList = ChangeListView.Empty(ChangeSection.Staged);
    private IReadOnlyList<ChangeEntryViewModel> _conflicts = [];

    public ChangesViewModel(
        IRepositorySessionService sessions,
        IRepositoryChangesWorkflow workflow,
        OperationStateViewModel state,
        ChangeActions actions,
        IgnoreViewModel ignore)
    {
        _sessions = sessions;
        Ignore = ignore;
        Ignore.Attach(Selection);
        _state = state;
        Discard = actions.Discard;
        Discard.Attach(Selection);
        Operation = actions.Operation;
        ConflictActions = actions.Conflicts;
        ConflictActions.Resolved += OnConflictResolved;
        ConflictEditor = actions.Editor;
        ConflictEditor.Resolved += OnConflictResolved;
        ConflictEditor.MoveRequested += OnMoveRequested;
        Options = actions.List;
        Options.Changed += OnOptionsChanged;
        Selection.Selected += OnSelected;
        Staging = new ChangeStagingCommands(workflow, state, this);

        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
        Rebuild(sessions.Current);
    }

    /// <summary>Raised with the comparison to display, or null when nothing is selected.</summary>
    public event EventHandler<ComparisonSelection?>? ComparisonSelected;

    public DiscardViewModel Discard { get; }

    /// <summary>Ignore… for the untracked files selected in the Changes list.</summary>
    public IgnoreViewModel Ignore { get; }

    /// <summary>The bar shown while a merge, rebase, cherry-pick or revert is paused; it reports on these conflicts.</summary>
    public OperationBarViewModel Operation { get; }

    /// <summary>Mark resolved, Keep and Delete for the selected conflicted file.</summary>
    public ConflictActionsViewModel ConflictActions { get; }

    /// <summary>The built-in conflict editor for the selected conflicted file.</summary>
    public ConflictEditorHost ConflictEditor { get; }

    /// <summary>The filter box, the list/tree switch and the closed folders.</summary>
    public ChangeListOptionsViewModel Options { get; }

    /// <summary>The selected file or folder row.</summary>
    public ChangeSelectionViewModel Selection { get; } = new();

    /// <summary>Stage and Unstage for files, folders, everything shown, and the selected row.</summary>
    public ChangeStagingCommands Staging { get; }

    public AsyncActionCommand StageAllCommand => Staging.StageAll;

    public AsyncActionCommand UnstageAllCommand => Staging.UnstageAll;

    /// <summary>The snapshot the lists show; staging acts on it.</summary>
    public RepositorySnapshot? Snapshot => _snapshot;

    /// <summary>What the Changes section shows.</summary>
    public ChangeListView WorkingList => _workingList;

    /// <summary>What the Staged section shows.</summary>
    public ChangeListView StagedList => _stagedList;

    /// <summary>Every unstaged file, filtered or not.</summary>
    public IReadOnlyList<ChangeEntryViewModel> Working => _workingList.All;

    /// <summary>Every staged file, filtered or not: what a commit takes.</summary>
    public IReadOnlyList<ChangeEntryViewModel> Staged => _stagedList.All;

    public IReadOnlyList<ChangeEntryViewModel> Conflicts => _conflicts;

    public int WorkingCount => Working.Count;

    public int StagedCount => Staged.Count;

    public int ConflictCount => _conflicts.Count;

    /// <summary>A repository is open and nothing has changed: the pane shows "No local changes".</summary>
    public bool IsClean => ChangeSections.IsClean(_snapshot);

    public bool HasLists => !IsClean;

    public bool HasStaged => Staged.Count > 0;

    public bool HasWorking => Working.Count > 0;

    /// <summary>"Stage files or hunks to commit them" under an empty Staged section.</summary>
    public bool ShowsStagedNote => !HasStaged && HasLists;

    /// <summary>"Everything is staged" under an empty Changes section.</summary>
    public bool ShowsWorkingNote => !HasWorking && HasStaged;

    public bool HasConflicts => _conflicts.Count > 0;

    /// <summary>The selected conflicted or unstaged file (see <see cref="Selection"/>).</summary>
    public ChangeEntryViewModel? SelectedWorking
    {
        get => Selection.Working;
        set => Selection.Working = value;
    }

    /// <summary>The selected staged file (see <see cref="Selection"/>).</summary>
    public ChangeEntryViewModel? SelectedStaged
    {
        get => Selection.Staged;
        set => Selection.Staged = value;
    }

    /// <summary>After a commit: select the first listed file (conflicts, then staged, then changes), or nothing.</summary>
    public void SelectFirst()
    {
        if (!ReferenceEquals(_snapshot, _sessions.Current))
        {
            Rebuild(_sessions.Current);
        }

        var first = _conflicts.Concat(_stagedList.Files).Concat(_workingList.Files).FirstOrDefault();
        Selection.Reset(first);
        ComparisonSelected?.Invoke(this, first?.Comparison);
    }

    // The resolved file moved to Staged: go on to the next conflict (or the first staged file when none is left).
    private void OnConflictResolved(object? sender, EventArgs e) => RunOnUiContext(SelectFirst);

    // F8 / Shift+F8 past the last (or first) open region: the next (or previous) conflicted file, wrapping around.
    private void OnMoveRequested(object? sender, bool forward) => SelectedWorking = ChangeSections.NextConflict(_conflicts, SelectedWorking, forward) ?? SelectedWorking;

    private void OnSelected(object? sender, ComparisonSelection comparison) => ComparisonSelected?.Invoke(this, comparison);

    private void OnBusyChanged(object? sender, EventArgs e) => Staging.Refresh();

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() =>
        {
            Rebuild(snapshot);
            ComparisonSelected?.Invoke(this, Selection.File?.Comparison);
        });

    // The filter, the view or a folder changed: the diff stays, unless the file it shows is no longer listed (then it
    // shows the selected file that took its place, or nothing). Run on the UI context (as a refresh is) so the lists
    // hear of the new rows while the selection is being carried over; a click's context can differ, and the lists
    // would then clear their selection after it.
    private void OnOptionsChanged(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            var before = Selection.File;
            Rebuild(_snapshot);
            if (before is not null && (Selection.File?.Path != before.Path || Selection.File.Section != before.Section))
            {
                ComparisonSelected?.Invoke(this, Selection.File?.Comparison);
            }
        });

    // Selection is restored by path (and section) after the lists are replaced, because the list control
    // clears its selection whenever its items change. Rows are rebuilt from fresh entries so the tree layout binds anew.
    private void Rebuild(RepositorySnapshot? snapshot)
    {
        Selection.Rebuild(
            () =>
            {
                _snapshot = snapshot;
                _workingList = ChangeListView.Build(ChangeSection.Working, Build(snapshot, ChangeSection.Working, Staging.Stage, Staging.StageRow, Discard.RequestCommand), Options, Staging.StageFolder);
                _stagedList = ChangeListView.Build(ChangeSection.Staged, Build(snapshot, ChangeSection.Staged, Staging.Unstage, Staging.UnstageRow), Options, Staging.UnstageFolder);
                _conflicts = Build(snapshot, ChangeSection.Conflict, null, null);
                ConflictEditor.Rows.Attach(_conflicts);
                foreach (var name in new[] { nameof(WorkingList), nameof(StagedList), nameof(Working), nameof(Staged), nameof(Conflicts), nameof(WorkingCount), nameof(StagedCount), nameof(ConflictCount), nameof(IsClean), nameof(HasLists), nameof(HasStaged), nameof(HasWorking), nameof(ShowsStagedNote), nameof(ShowsWorkingNote), nameof(HasConflicts) })
                {
                    Raise(name);
                }
            },
            previous => ChangeSections.Reselect(previous, [.. _workingList.Files], [.. _stagedList.Files], _conflicts),
            folder => List(folder.Section).Folder(folder.Path),
            section => List(section).Rows);
        Staging.Refresh();
    }

    // Conflicts never hold more than the one selected row, so only the Staged and Changes lists are looked up.
    private ChangeListView List(ChangeSection section) => section == ChangeSection.Staged ? _stagedList : _workingList;

    private static IReadOnlyList<ChangeEntryViewModel> Build(RepositorySnapshot? snapshot, ChangeSection section, ICommand? command, ICommand? rowCommand, ICommand? discard = null)
    {
        var files = section switch
        {
            ChangeSection.Staged => ChangeSections.Staged(snapshot),
            ChangeSection.Conflict => ChangeSections.Conflicts(snapshot),
            _ => ChangeSections.Working(snapshot)
        };
        return snapshot is null ? [] : files.Select(file => new ChangeEntryViewModel(file, section, snapshot, command, discard) { RowCommand = rowCommand }).ToArray();
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
        ConflictActions.Resolved -= OnConflictResolved;
        ConflictEditor.Resolved -= OnConflictResolved;
        ConflictEditor.MoveRequested -= OnMoveRequested;
        Options.Changed -= OnOptionsChanged;
        Selection.Selected -= OnSelected;
        ConflictEditor.Dispose();
        Discard.Dispose();
        Ignore.Dispose();
        Operation.Dispose();
        ConflictActions.Dispose();
        Options.Dispose();
        Selection.Dispose();
    }
}
