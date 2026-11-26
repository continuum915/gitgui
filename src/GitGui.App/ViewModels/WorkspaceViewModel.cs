using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>
/// The middle and main panes: which mode is shown (Changes, History, Compare or the File tab), what the
/// main pane displays, and which source drives the diff. Only the visible source may drive the diff; the
/// other source's selection is remembered, not shown. A stash chosen in the sidebar takes the main pane without
/// moving the middle pane; one selection drives the main pane at a time, so choosing a stash deselects the visible
/// mode's file or commit, and choosing a file, a commit or a view clears the stash.
/// </summary>
public sealed class WorkspaceViewModel : ViewModelBase
{
    private readonly WorkspaceStash _stash;
    private ComparisonSelection? _changesSelection;

    public WorkspaceViewModel(ChangesViewModel changes, CommitViewModel commit, WorkspaceModes modes, DiffViewModel diff, PaneLayoutViewModel panes)
    {
        Panes = panes;
        Changes = changes;
        Commit = commit;
        Modes = modes;
        Diff = diff;
        _stash = new WorkspaceStash(diff, OnStashShown);
        File = new FileHistoryEntry(modes.FileHistory, modes.Blame.Options, () => Modes.Mode, ShowMode);
        diff.FileEntry = Compare.FileEntry = File;
        ShowChangesCommand = new RelayCommand(() => ShowMode(WorkspaceMode.Changes));
        ShowHistoryCommand = new RelayCommand(() => ShowMode(WorkspaceMode.History));
        ShowCompareCommand = new RelayCommand(() => ShowMode(WorkspaceMode.Compare));
        Changes.ComparisonSelected += OnComparisonSelected;
        Changes.PropertyChanged += OnChangesChanged;
        Commit.Committed += OnCommitted;
        History.PropertyChanged += OnModeSourceChanged;
        Compare.PropertyChanged += OnModeSourceChanged;
        FileHistory.PropertyChanged += OnModeSourceChanged;
        History.DiffSourceChanged += OnModeDiffSourceChanged;
        Compare.DiffSourceChanged += OnModeDiffSourceChanged;
        FileHistory.DiffSourceChanged += OnModeDiffSourceChanged;
        Compare.Sides.ShowRequested += OnCompareRequested;
    }

    /// <summary>Splitter positions: sidebar width and the middle pane's width per mode.</summary>
    public PaneLayoutViewModel Panes { get; }

    public ChangesViewModel Changes { get; }

    public CommitViewModel Commit { get; }

    public WorkspaceModes Modes { get; }

    public HistoryViewModel History => Modes.History;

    public CompareViewModel Compare => Modes.Compare;

    public FileHistoryViewModel FileHistory => Modes.FileHistory;

    /// <summary>Opens, shows (Ctrl+4) and closes the File tab.</summary>
    public FileHistoryEntry File { get; }

    public DiffViewModel Diff { get; }

    public IRelayCommand ShowChangesCommand { get; }

    public IRelayCommand ShowHistoryCommand { get; }

    public IRelayCommand ShowCompareCommand { get; }

    public bool IsChanges => Modes.Mode == WorkspaceMode.Changes;

    public bool IsHistory => Modes.Mode == WorkspaceMode.History;

    public bool IsCompare => Modes.Mode == WorkspaceMode.Compare;

    public bool IsFile => Modes.Mode == WorkspaceMode.File;

    /// <summary>The main pane shows a stash from the sidebar.</summary>
    public bool IsStash => _stash.IsShown;

    /// <summary>The sidebar's Changes row is the selected item (not while a stash is shown).</summary>
    public bool ChangesRowSelected => IsChanges && !IsStash;

    public bool HistoryRowSelected => IsHistory && !IsStash;

    public bool CompareRowSelected => IsCompare && !IsStash;

    /// <summary>Changed files (a file staged and unstaged counts once), shown on the Changes tab and sidebar row.</summary>
    public string ChangeCountText => ChangeSections.CountText(Changes.Working.Concat(Changes.Staged).Concat(Changes.Conflicts));

    /// <summary>
    /// What the main pane shows; the view picks a template by type. A conflicted file gets its own type so it
    /// can move from "resolve in your merge tool" to a built-in merge editor without touching the diff.
    /// </summary>
    public object MainContent =>
        IsStash ? _stash.Content! :
        Modes.Content(Diff) is { } content ? content
        : (Changes.SelectedWorking ?? Changes.SelectedStaged) is { Section: ChangeSection.Conflict } conflict ? Conflict(conflict)
        : Changes.IsClean ? MainPaneMessage.WorkingTreeClean
        : Diff;

    // A delete conflict keeps its Keep / Delete panel; any other conflicted file opens in the built-in editor, which
    // falls back to that panel for files it can't show.
    private object Conflict(ChangeEntryViewModel entry)
    {
        var panel = new ConflictedFileViewModel(entry, Diff, Changes.ConflictActions);
        return panel.IsDeleteConflict ? panel : Changes.ConflictEditor.For(entry.Path, panel);
    }

    /// <summary>Lets the sidebar's stash list put the selected stash in the main pane.</summary>
    public void AttachStashDetail(StashDetailsViewModel stash) => _stash.Attach(stash);

    /// <summary>Shows a mode. Switching clears the stash through OnModeSourceChanged; choosing the mode already shown clears it here.</summary>
    public void ShowMode(WorkspaceMode mode)
    {
        if (!Modes.Show(mode))
        {
            _stash.Clear();
        }
    }

    private void OnStashShown(bool shown)
    {
        if (shown)
        {
            Deselect();
        }
        else
        {
            Modes.ShowDiff(Diff, _changesSelection);
        }

        RaiseMainPane();
    }

    // The visible mode's file or commit stops being the selected item; the hidden mode keeps its own.
    private void Deselect()
    {
        if (IsChanges)
        {
            _changesSelection = null;
            Changes.SelectedWorking = null;
            Changes.SelectedStaged = null;
        }
        else
        {
            Modes.Deselect();
        }
    }

    private void RaiseMainPane()
    {
        foreach (var name in new[] { nameof(IsChanges), nameof(IsHistory), nameof(IsCompare), nameof(IsFile), nameof(IsStash), nameof(ChangesRowSelected), nameof(HistoryRowSelected), nameof(CompareRowSelected), nameof(MainContent) })
        {
            Raise(name);
        }
    }

    private void OnComparisonSelected(object? sender, ComparisonSelection? selection)
    {
        _changesSelection = selection;
        if (IsChanges && IsStash)
        {
            // A refresh with nothing selected keeps the stash; choosing a file clears it, which shows the file.
            if (selection is not null)
            {
                _stash.Clear();
            }
        }
        else if (IsChanges)
        {
            Diff.Show(selection);
            Raise(nameof(MainContent));
        }
    }

    private void OnCommitted(object? sender, EventArgs e) => Changes.SelectFirst();

    private void OnCompareRequested(object? sender, EventArgs e) => ShowMode(WorkspaceMode.Compare);

    // A mode being shown drives the diff with its selection; one being hidden hands it back only when Changes is next.
    private void OnModeDiffSourceChanged(object? sender, object? selection) => Modes.Route(IsStash ? null : Diff, sender, selection, _changesSelection);

    private void OnModeSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HistoryViewModel.IsActive))
        {
            _stash.Clear();
            RaiseMainPane();
        }
        else if (e.PropertyName is nameof(HistoryViewModel.SelectedCommit) or nameof(CompareViewModel.SelectedFile) or nameof(FileHistoryViewModel.SelectedRow))
        {
            if (Modes.HasSelection)
            {
                _stash.Clear();
            }

            Raise(nameof(MainContent));
        }
    }

    private void OnChangesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChangesViewModel.Working) or nameof(ChangesViewModel.Staged) or nameof(ChangesViewModel.Conflicts))
        {
            Raise(nameof(ChangeCountText));
            Raise(nameof(MainContent));
        }
    }

    protected override void OnDisposed()
    {
        Changes.ComparisonSelected -= OnComparisonSelected;
        Changes.PropertyChanged -= OnChangesChanged;
        Commit.Committed -= OnCommitted;
        History.PropertyChanged -= OnModeSourceChanged;
        Compare.PropertyChanged -= OnModeSourceChanged;
        FileHistory.PropertyChanged -= OnModeSourceChanged;
        History.DiffSourceChanged -= OnModeDiffSourceChanged;
        Compare.DiffSourceChanged -= OnModeDiffSourceChanged;
        FileHistory.DiffSourceChanged -= OnModeDiffSourceChanged;
        Compare.Sides.ShowRequested -= OnCompareRequested;
        _stash.Dispose();

        Changes.Dispose();
        Commit.Dispose();
        Modes.Dispose();
        Diff.Dispose();
        Panes.Dispose();
    }
}
