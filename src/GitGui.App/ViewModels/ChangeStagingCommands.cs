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
        StageFolder = Command(FileAction.Stage, row => ((ChangeFolderViewModel)row!).Paths);
        UnstageFolder = Command(FileAction.Unstage, row => ((ChangeFolderViewModel)row!).Paths);
        StageAll = Command(FileAction.Stage, _ => [.. _changes.WorkingList.Shown.Select(entry => entry.Path)], () => _changes.WorkingList.HasShown);
        UnstageAll = Command(FileAction.Unstage, _ => [.. _changes.StagedList.Shown.Select(entry => entry.Path)], () => _changes.StagedList.HasShown);
        ActOnWorking = Command(FileAction.Stage, _ => Selected(ChangeSection.Working));
        ActOnStaged = Command(FileAction.Unstage, _ => Selected(ChangeSection.Staged));
    }

    /// <summary>A file row's Stage; the parameter is the row.</summary>
    public AsyncActionCommand Stage { get; }

    /// <summary>A file row's Unstage; the parameter is the row.</summary>
    public AsyncActionCommand Unstage { get; }

    /// <summary>A folder row's Stage; the parameter is the folder.</summary>
    public AsyncActionCommand StageFolder { get; }

    /// <summary>A folder row's Unstage; the parameter is the folder.</summary>
    public AsyncActionCommand UnstageFolder { get; }

    /// <summary>Stages the shown unstaged files (all of them unless the filter hides some).</summary>
    public AsyncActionCommand StageAll { get; }

    /// <summary>Unstages the shown staged files (all of them unless the filter hides some).</summary>
    public AsyncActionCommand UnstageAll { get; }

    /// <summary>Space or Enter in the Changes list: stages the selected file or folder.</summary>
    public AsyncActionCommand ActOnWorking { get; }

    /// <summary>Space or Enter in the Staged list: unstages the selected file or folder.</summary>
    public AsyncActionCommand ActOnStaged { get; }

    /// <summary>Re-reads whether each command can run (Git busy or idle, the lists changed).</summary>
    public void Refresh()
    {
        foreach (var command in new[] { Stage, Unstage, StageFolder, UnstageFolder, StageAll, UnstageAll, ActOnWorking, ActOnStaged })
        {
            command.RaiseCanExecuteChanged();
        }
    }

    // The selected folder's files, else the selected file, when the selection is in this section.
    private IReadOnlyList<string> Selected(ChangeSection section)
    {
        var entry = section == ChangeSection.Staged ? _changes.Selection.Staged : _changes.Selection.Working;
        return _changes.Selection.Folder is { } folder && folder.Section == section ? folder.Paths
            : entry is not null && entry.Section == section ? [entry.Path]
            : [];
    }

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
