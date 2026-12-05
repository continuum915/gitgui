using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>A centred message in the main pane, e.g. "Working tree clean".</summary>
public sealed record MainPaneMessage(string Title, string Subtitle)
{
    /// <summary>The main pane in History before a commit is chosen.</summary>
    public static MainPaneMessage SelectCommit { get; } = new("Select a commit", "Its message and changed files appear here.");

    /// <summary>The main pane in Compare before a file is chosen, or when the sides are identical.</summary>
    public static MainPaneMessage SelectCompareFile { get; } = new("Select a file", "Its differences between A and B appear here.");

    /// <summary>The main pane in the File tab before a revision is chosen, or when the file has none.</summary>
    public static MainPaneMessage SelectRevision { get; } = new("Select a revision", "The file's diff in that commit appears here.");

    /// <summary>The main pane while the open repository has nothing to commit.</summary>
    public static MainPaneMessage WorkingTreeClean { get; } = new("Working tree clean", "Nothing to commit. Push when you are ready.");
}

/// <summary>The History main pane: the commit's details (header and files) beside the shared diff.</summary>
public sealed record CommitDetailContent(CommitDetailsViewModel Details, DiffViewModel Diff, HistoryViewModel History);

/// <summary>The main pane for a stash chosen in the sidebar: its header and files beside the shared diff.</summary>
public sealed record StashDetailContent(StashDetailsViewModel Details, DiffViewModel Diff);

/// <summary>The File tab's main pane: the selected revision's short header above its diff.</summary>
public sealed record FileHistoryContent(FileHistoryViewModel File, DiffViewModel Diff, BlameViewModel Blame)
{
    public FileViewOptionsViewModel View => Blame.Options;
}

public enum WorkspaceMode
{
    Changes,
    History,
    Compare,

    /// <summary>The closable File tab.</summary>
    File
}

/// <summary>
/// History, Compare and the File tab, and which of the four modes is shown (Changes when none is active); History's
/// commit-action dialogs live with it. Each mode's main pane and selection are answered here, so the workspace only
/// adds Changes and the stash.
/// </summary>
public sealed class WorkspaceModes(HistoryViewModel history, CompareViewModel compare, CommitActionDialogs commitActions, FileHistoryViewModel fileHistory, BlameViewModel blame) : IDisposable
{
    private CommitDetailContent? _historyDetail;
    private FileHistoryContent? _fileContent;

    public HistoryViewModel History { get; } = history;

    public CompareViewModel Compare { get; } = compare;

    /// <summary>The File tab's revision list; open while a file is shown.</summary>
    public FileHistoryViewModel FileHistory { get; } = fileHistory;

    /// <summary>The File tab's Blame view and its Diff | Blame toggle.</summary>
    public BlameViewModel Blame { get; } = blame;

    /// <summary>Revert and reset, opened from History's rows and the palette.</summary>
    public CommitActionDialogs CommitActions { get; } = commitActions;

    public WorkspaceMode Mode =>
        FileHistory.IsActive ? WorkspaceMode.File
        : Compare.IsActive ? WorkspaceMode.Compare
        : History.IsActive ? WorkspaceMode.History
        : WorkspaceMode.Changes;

    /// <summary>Whether the shown mode (other than Changes) has a commit, file or revision selected.</summary>
    public bool HasSelection => Mode switch
    {
        WorkspaceMode.History => History.SelectedCommit is not null,
        WorkspaceMode.Compare => Compare.SelectedFile is not null,
        WorkspaceMode.File => FileHistory.SelectedRow is not null,
        _ => false
    };

    /// <summary>
    /// Shows <paramref name="mode"/>: the new mode activates before the old one is hidden, so a hidden mode never drives the
    /// diff in between. Returns false when it was already shown.
    /// </summary>
    public bool Show(WorkspaceMode mode)
    {
        if (Mode == mode)
        {
            return false;
        }

        History.IsActive |= mode == WorkspaceMode.History;
        Compare.IsActive |= mode == WorkspaceMode.Compare;
        FileHistory.IsActive |= mode == WorkspaceMode.File;
        History.IsActive &= mode == WorkspaceMode.History;
        Compare.IsActive &= mode == WorkspaceMode.Compare;
        FileHistory.IsActive &= mode == WorkspaceMode.File;
        return true;
    }

    /// <summary>Puts the shown mode's selection in the diff (Changes' own selection is kept by the workspace).</summary>
    public void ShowDiff(DiffViewModel diff, ComparisonSelection? changesSelection)
    {
        switch (Mode)
        {
            case WorkspaceMode.Compare:
                diff.ShowCompareFile(Compare.Current);
                break;
            case WorkspaceMode.History:
                diff.ShowCommitFile(History.Details.Current);
                break;
            case WorkspaceMode.File:
                diff.ShowFileRevision(FileHistory.Current);
                break;
            default:
                diff.Show(changesSelection);
                break;
        }
    }

    /// <summary>
    /// Routes a mode's DiffSourceChanged: a mode being shown drives the diff with its selection; one being hidden hands it
    /// back only when Changes is next (switching between two other modes, the new one already drove it). A null diff (a stash
    /// holds the main pane) is left alone.
    /// </summary>
    public void Route(DiffViewModel? diff, object? sender, object? selection, ComparisonSelection? changesSelection)
    {
        if (diff is null)
        {
            return;
        }

        switch (sender)
        {
            case HistoryViewModel { IsActive: true }:
                diff.ShowCommitFile(selection as CommitFileSelection);
                break;
            case CompareViewModel { IsActive: true }:
                diff.ShowCompareFile(selection as CompareFileSelection);
                break;
            case FileHistoryViewModel { IsActive: true }:
                diff.ShowFileRevision(selection as FileRevisionSelection);
                break;
            default:
                if (Mode == WorkspaceMode.Changes)
                {
                    diff.Show(changesSelection);
                }

                break;
        }
    }

    /// <summary>What the shown mode puts in the main pane, or null in Changes (the workspace decides that one).</summary>
    public object? Content(DiffViewModel diff) => Mode switch
    {
        WorkspaceMode.Compare => Compare.SelectedFile is null ? MainPaneMessage.SelectCompareFile : diff,
        WorkspaceMode.History => History.SelectedCommit is null ? MainPaneMessage.SelectCommit : _historyDetail ??= new CommitDetailContent(History.Details, diff, History),
        WorkspaceMode.File => FileHistory.SelectedRow is null ? MainPaneMessage.SelectRevision : _fileContent ??= new FileHistoryContent(FileHistory, diff, Blame),
        _ => null
    };

    /// <summary>The shown mode's commit, file or revision stops being selected (a stash took the main pane).</summary>
    public void Deselect()
    {
        switch (Mode)
        {
            case WorkspaceMode.Compare:
                Compare.SelectedFile = null;
                break;
            case WorkspaceMode.File:
                FileHistory.SelectedRow = null;
                break;
            default:
                History.SelectedCommit = null;
                break;
        }
    }

    public void Dispose()
    {
        History.Dispose();
        Compare.Dispose();
        FileHistory.Dispose();
        Blame.Dispose();
        Blame.Options.Dispose();
        CommitActions.Dispose();
    }
}

/// <summary>
/// The one way into the File tab, shared by the diff header buttons, the file-row menus and the palette:
/// <see cref="OpenCommand"/> shows a <see cref="FileHistoryRequest"/>, replacing the open file. Closing returns to
/// the tab the File tab was opened from; Ctrl+4 shows it while it is open.
/// </summary>
public sealed class FileHistoryEntry
{
    private readonly FileHistoryViewModel _file;
    private readonly FileViewOptionsViewModel _options;
    private readonly Func<WorkspaceMode> _mode;
    private readonly Action<WorkspaceMode> _show;
    private WorkspaceMode _previous = WorkspaceMode.Changes;

    public FileHistoryEntry(FileHistoryViewModel file, FileViewOptionsViewModel options, Func<WorkspaceMode> mode, Action<WorkspaceMode> show)
    {
        _file = file;
        _options = options;
        _mode = mode;
        _show = show;
        OpenCommand = new RelayCommand<FileHistoryRequest?>(request => Open(request!), request => request is not null);
        ShowCommand = new RelayCommand(Show, () => file.IsOpen);
        CloseCommand = new RelayCommand(file.Close);
        file.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FileHistoryViewModel.IsOpen))
            {
                OnOpenChanged();
            }
        };
    }

    /// <summary>Opens the File tab with the request (parameter).</summary>
    public IRelayCommand<FileHistoryRequest?> OpenCommand { get; }

    /// <summary>Ctrl+4: shows the File tab while a file is open.</summary>
    public IRelayCommand ShowCommand { get; }

    /// <summary>The tab's ×: closes the file and returns to the tab it was opened from.</summary>
    public IRelayCommand CloseCommand { get; }

    public void Open(FileHistoryRequest request)
    {
        _file.Open(request);
        if (request.View is { } view)
        {
            _ = _options.SetViewAsync(view);
        }

        Show();
    }

    // Remembers the tab shown before, for Close.
    private void Show()
    {
        if (_mode() != WorkspaceMode.File)
        {
            _previous = _mode();
        }

        _show(WorkspaceMode.File);
    }

    // Closed by the × or because another repository was opened: leave the tab if it is shown.
    private void OnOpenChanged()
    {
        ShowCommand.NotifyCanExecuteChanged();
        if (!_file.IsOpen && _mode() == WorkspaceMode.File)
        {
            _show(_previous);
        }
    }
}
