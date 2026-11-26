using System.Windows.Input;
using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>Working-tree, staged, and conflict lists with selection and stage/unstage intents.</summary>
public sealed class ChangesViewModel : ViewModelBase
{
    private readonly IRepositorySessionService _sessions;
    private readonly IRepositoryChangesWorkflow _workflow;
    private readonly OperationStateViewModel _state;
    private readonly AsyncActionCommand _stage;
    private readonly AsyncActionCommand _unstage;
    private RepositorySnapshot? _snapshot;
    private IReadOnlyList<ChangeEntryViewModel> _working = [];
    private IReadOnlyList<ChangeEntryViewModel> _staged = [];
    private IReadOnlyList<ChangeEntryViewModel> _conflicts = [];
    private ChangeEntryViewModel? _selectedWorking;
    private ChangeEntryViewModel? _selectedStaged;
    private bool _rebuilding;

    public ChangesViewModel(
        IRepositorySessionService sessions,
        IRepositoryChangesWorkflow workflow,
        OperationStateViewModel state,
        ChangeActions actions)
    {
        _sessions = sessions;
        _workflow = workflow;
        _state = state;
        Discard = actions.Discard;
        Operation = actions.Operation;
        ConflictActions = actions.Conflicts;
        ConflictActions.Resolved += OnConflictResolved;
        ConflictEditor = actions.Editor;
        ConflictEditor.Resolved += OnConflictResolved;
        ConflictEditor.MoveRequested += OnMoveRequested;

        _stage = new AsyncActionCommand(entry => ApplyAsync(FileAction.Stage, [((ChangeEntryViewModel)entry!).Path]), state.Report, _ => CanAct);
        _unstage = new AsyncActionCommand(entry => ApplyAsync(FileAction.Unstage, [((ChangeEntryViewModel)entry!).Path]), state.Report, _ => CanAct);
        StageAllCommand = new AsyncActionCommand(_ => ApplyAsync(FileAction.Stage, PathsOf(Working)), state.Report, _ => CanAct && Working.Count > 0);
        UnstageAllCommand = new AsyncActionCommand(_ => ApplyAsync(FileAction.Unstage, PathsOf(Staged)), state.Report, _ => CanAct && Staged.Count > 0);

        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnCommandStateChanged;
        Rebuild(sessions.Current);
    }

    /// <summary>Raised with the comparison to display, or null when nothing is selected.</summary>
    public event EventHandler<ComparisonSelection?>? ComparisonSelected;

    public DiscardViewModel Discard { get; }

    /// <summary>The bar shown while a merge, rebase, cherry-pick or revert is paused; it reports on these conflicts.</summary>
    public OperationBarViewModel Operation { get; }

    /// <summary>Mark resolved, Keep and Delete for the selected conflicted file.</summary>
    public ConflictActionsViewModel ConflictActions { get; }

    /// <summary>The built-in conflict editor for the selected conflicted file.</summary>
    public ConflictEditorHost ConflictEditor { get; }

    public AsyncActionCommand StageAllCommand { get; }

    public AsyncActionCommand UnstageAllCommand { get; }

    public IReadOnlyList<ChangeEntryViewModel> Working => _working;

    public IReadOnlyList<ChangeEntryViewModel> Staged => _staged;

    public IReadOnlyList<ChangeEntryViewModel> Conflicts => _conflicts;

    public int WorkingCount => _working.Count;

    public int StagedCount => _staged.Count;

    public int ConflictCount => _conflicts.Count;

    /// <summary>A repository is open and nothing has changed: the pane shows "No local changes".</summary>
    public bool IsClean => ChangeSections.IsClean(_snapshot);

    public bool HasLists => !IsClean;

    public bool HasStaged => _staged.Count > 0;

    public bool HasWorking => _working.Count > 0;

    /// <summary>"Stage files or hunks to commit them" under an empty Staged section.</summary>
    public bool ShowsStagedNote => !HasStaged && HasLists;

    /// <summary>"Everything is staged" under an empty Changes section.</summary>
    public bool ShowsWorkingNote => !HasWorking && HasStaged;

    public bool HasConflicts => _conflicts.Count > 0;

    public ChangeEntryViewModel? SelectedWorking
    {
        get => _selectedWorking;
        set
        {
            if (_rebuilding)
            {
                _selectedWorking = value;
            }
            else if (SetField(ref _selectedWorking, value) && value is not null)
            {
                _selectedStaged = null;
                Raise(nameof(SelectedStaged));
                ComparisonSelected?.Invoke(this, value.Comparison);
            }
        }
    }

    public ChangeEntryViewModel? SelectedStaged
    {
        get => _selectedStaged;
        set
        {
            if (_rebuilding)
            {
                _selectedStaged = value;
            }
            else if (SetField(ref _selectedStaged, value) && value is not null)
            {
                _selectedWorking = null;
                Raise(nameof(SelectedWorking));
                ComparisonSelected?.Invoke(this, value.Comparison);
            }
        }
    }

    /// <summary>After a commit: select the first listed file (conflicts, then staged, then changes), or nothing.</summary>
    public void SelectFirst()
    {
        if (!ReferenceEquals(_snapshot, _sessions.Current))
        {
            Rebuild(_sessions.Current);
        }

        var first = _conflicts.Concat(_staged).Concat(_working).FirstOrDefault();
        _selectedStaged = first is { Section: ChangeSection.Staged } ? first : null;
        _selectedWorking = first is { Section: not ChangeSection.Staged } ? first : null;
        Raise(nameof(SelectedWorking));
        Raise(nameof(SelectedStaged));
        ComparisonSelected?.Invoke(this, first?.Comparison);
    }

    // The resolved file moved to Staged: go on to the next conflict (or the first staged file when none is left).
    private void OnConflictResolved(object? sender, EventArgs e) => RunOnUiContext(SelectFirst);

    // F8 / Shift+F8 past the last (or first) open region: the next (or previous) conflicted file, wrapping around.
    private void OnMoveRequested(object? sender, bool forward) => SelectedWorking = ChangeSections.NextConflict(_conflicts, _selectedWorking, forward) ?? _selectedWorking;

    private bool CanAct => !_state.IsBusy && _snapshot is { IsStale: false };

    private static string[] PathsOf(IReadOnlyList<ChangeEntryViewModel> entries) =>
        entries.Select(entry => entry.Path).ToArray();

    private async Task ApplyAsync(FileAction action, IReadOnlyList<string> paths)
    {
        // Identity comes from the snapshot the user is looking at, never from editable input.
        if (_snapshot is not { } snapshot)
        {
            return;
        }

        var outcome = await _workflow.ApplyAsync(new FileActionRequest(snapshot.Session.Id, snapshot.Revision, action, paths));
        _state.Show(outcome);
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() =>
        {
            Rebuild(snapshot);
            ComparisonSelected?.Invoke(this, (_selectedWorking ?? _selectedStaged)?.Comparison);
        });

    // Selection is restored by path (and section) after the lists are replaced, because the list control
    // clears its selection whenever its items change.
    private void Rebuild(RepositorySnapshot? snapshot)
    {
        _rebuilding = true;
        try
        {
            var previous = _selectedWorking ?? _selectedStaged;
            _snapshot = snapshot;

            _working = Build(snapshot, ChangeSections.Working(snapshot), ChangeSection.Working, _stage, Discard.RequestCommand);
            _staged = Build(snapshot, ChangeSections.Staged(snapshot), ChangeSection.Staged, _unstage);
            _conflicts = Build(snapshot, ChangeSections.Conflicts(snapshot), ChangeSection.Conflict, null);
            ConflictEditor.Rows.Attach(_conflicts);
            RaiseLists();

            var follow = ChangeSections.Reselect(previous, _working, _staged, _conflicts);
            _selectedWorking = follow is { Section: not ChangeSection.Staged } ? follow : null;
            _selectedStaged = follow is { Section: ChangeSection.Staged } ? follow : null;
            Raise(nameof(SelectedWorking));
            Raise(nameof(SelectedStaged));
        }
        finally
        {
            _rebuilding = false;
        }

        OnCommandStateChanged(this, EventArgs.Empty);
    }

    private void RaiseLists()
    {
        foreach (var name in new[] { nameof(Working), nameof(Staged), nameof(Conflicts), nameof(WorkingCount), nameof(StagedCount), nameof(ConflictCount), nameof(IsClean), nameof(HasLists), nameof(HasStaged), nameof(HasWorking), nameof(ShowsStagedNote), nameof(ShowsWorkingNote), nameof(HasConflicts) })
        {
            Raise(name);
        }
    }

    private static IReadOnlyList<ChangeEntryViewModel> Build(
        RepositorySnapshot? snapshot,
        IReadOnlyList<GitFileStatus> files,
        ChangeSection section,
        AsyncActionCommand? command,
        ICommand? discard = null) =>
        snapshot is null
            ? []
            : files.Select(file => new ChangeEntryViewModel(file, section, snapshot, command, discard)).ToArray();

    private void OnCommandStateChanged(object? sender, EventArgs e)
    {
        _stage.RaiseCanExecuteChanged();
        _unstage.RaiseCanExecuteChanged();
        StageAllCommand.RaiseCanExecuteChanged();
        UnstageAllCommand.RaiseCanExecuteChanged();
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnCommandStateChanged;
        ConflictActions.Resolved -= OnConflictResolved;
        ConflictEditor.Resolved -= OnConflictResolved;
        ConflictEditor.MoveRequested -= OnMoveRequested;
        ConflictEditor.Dispose();
        Discard.Dispose();
        Operation.Dispose();
        ConflictActions.Dispose();
    }
}
