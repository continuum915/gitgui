using GitGui.App.Commands;
using GitGui.Application.Changes;

namespace GitGui.App.ViewModels;

/// <summary>
/// Stage and Unstage in the Changes pane: a file, a folder (the shown files inside it), all shown files, and Space or
/// Enter on the selected row. Each acts on the snapshot the user is looking at and is off while Git is busy.
/// </summary>
public sealed class ChangeStagingCommands
{
    private readonly IRepositoryChangesWorkflow _workflow;
    private readonly OperationStateViewModel _state;
    private readonly ChangesViewModel _changes;

    public ChangeStagingCommands(IRepositoryChangesWorkflow workflow, OperationStateViewModel state, ChangesViewModel changes)
    {
        _workflow = workflow;
        _state = state;
        _changes = changes;
        Stage = Command(FileAction.Stage, row => [((ChangeEntryViewModel)row!).Path]);
        Unstage = Command(FileAction.Unstage, row => [((ChangeEntryViewModel)row!).Path]);
        StageRow = Command(FileAction.Stage, row => Widen(row!, ChangeSection.Working));
        UnstageRow = Command(FileAction.Unstage, row => Widen(row!, ChangeSection.Staged));
        StageFolder = Command(FileAction.Stage, row => Widen(row!, ChangeSection.Working));
        UnstageFolder = Command(FileAction.Unstage, row => Widen(row!, ChangeSection.Staged));
        StageAll = Command(FileAction.Stage, _ => [.. _changes.WorkingList.Shown.Select(entry => entry.Path)], () => _changes.WorkingList.HasShown);
        UnstageAll = Command(FileAction.Unstage, _ => [.. _changes.StagedList.Shown.Select(entry => entry.Path)], () => _changes.StagedList.HasShown);
        ActOnWorking = Command(FileAction.Stage, _ => _changes.Selection.Paths(ChangeSection.Working));
        ActOnStaged = Command(FileAction.Unstage, _ => _changes.Selection.Paths(ChangeSection.Staged));
    }

    /// <summary>One file's Stage (the diff header's); the parameter is the row.</summary>
    public AsyncActionCommand Stage { get; }

    /// <summary>One file's Unstage (the diff header's); the parameter is the row.</summary>
    public AsyncActionCommand Unstage { get; }

    /// <summary>A file row's Stage button: every selected row when it is one of several selected, else the row.</summary>
    public AsyncActionCommand StageRow { get; }

    /// <summary>A file row's Unstage button: every selected row when it is one of several selected, else the row.</summary>
    public AsyncActionCommand UnstageRow { get; }

    /// <summary>A folder row's Stage; the parameter is the folder. Widens to the selection like <see cref="StageRow"/>.</summary>
    public AsyncActionCommand StageFolder { get; }

    /// <summary>A folder row's Unstage; the parameter is the folder. Widens to the selection like <see cref="UnstageRow"/>.</summary>
    public AsyncActionCommand UnstageFolder { get; }

    /// <summary>Stages the shown unstaged files (all of them unless the filter hides some).</summary>
    public AsyncActionCommand StageAll { get; }

    /// <summary>Unstages the shown staged files (all of them unless the filter hides some).</summary>
    public AsyncActionCommand UnstageAll { get; }

    /// <summary>Space or Enter in the Changes list, and its menu's Stage: stages the selected files and folders.</summary>
    public AsyncActionCommand ActOnWorking { get; }

    /// <summary>Space or Enter in the Staged list, and its menu's Unstage: unstages the selected files and folders.</summary>
    public AsyncActionCommand ActOnStaged { get; }

    /// <summary>Re-reads whether each command can run (Git busy or idle, the lists changed).</summary>
    public void Refresh()
    {
        foreach (var command in new[] { Stage, Unstage, StageRow, UnstageRow, StageFolder, UnstageFolder, StageAll, UnstageAll, ActOnWorking, ActOnStaged })
        {
            command.RaiseCanExecuteChanged();
        }
    }

    // A row's button acts on the whole selection when the row is one of several selected, else on the row alone.
    private IReadOnlyList<string> Widen(object row, ChangeSection section) =>
        _changes.Selection.IsMultiple && _changes.Selection.Rows(section).Contains(row) ? _changes.Selection.Paths(section)
        : row is ChangeFolderViewModel folder ? folder.Paths
        : [((ChangeEntryViewModel)row).Path];

    private AsyncActionCommand Command(FileAction action, Func<object?, IReadOnlyList<string>> paths, Func<bool>? available = null) =>
        new(parameter => ApplyAsync(action, paths(parameter)), _state.Report, _ => !_state.IsBusy && _changes.Snapshot is { IsStale: false } && (available?.Invoke() ?? true));

    private async Task ApplyAsync(FileAction action, IReadOnlyList<string> paths)
    {
        // Identity comes from the snapshot the user is looking at, never from editable input.
        if (_changes.Snapshot is not { } snapshot || paths.Count == 0)
        {
            return;
        }

        var outcome = await _workflow.ApplyAsync(new FileActionRequest(snapshot.Session.Id, snapshot.Revision, action, paths));
        _state.Show(outcome);
    }
}
