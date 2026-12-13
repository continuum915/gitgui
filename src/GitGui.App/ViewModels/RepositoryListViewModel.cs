using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// The repository list at the window's left edge: the repository groups, then the recent repositories outside every group, one row
/// per clone (<see cref="RepositoryClones"/>), each with its worktrees folded underneath. The filter (<see cref="RepositoryListFilter"/>)
/// searches names, folders, worktrees and branches; <see cref="Mode"/> shows it expanded, as a rail, or not at all.
/// </summary>
/// <remarks>Other clones' worktrees are read in the background while the list shows, and again after each refresh (F5, focus).</remarks>
public sealed class RepositoryListViewModel : ViewModelBase
{
    private readonly RepositoryMenuListsViewModel _lists;
    private readonly OperationStateViewModel _state;
    private readonly RepositoryClones _clones;
    private readonly Dictionary<string, bool> _unfolded = new(StringComparer.OrdinalIgnoreCase);
    private string _filter = string.Empty;
    private bool _recentCollapsed;
    private bool _reading;
    private int _total;
    private IReadOnlyList<RepositoryListSection> _sections = [];
    private IReadOnlyList<RepositoryRailItem> _rail = [];

    public RepositoryListViewModel(RepositoryMenuListsViewModel lists, IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _lists = lists;
        _state = state;
        _clones = new RepositoryClones(lists.Repository, lists.Worktrees);
        Mode = new RepositoryListModeViewModel(preferences, state);
        Menus = new RepositoryListMenus(lists, this);
        FocusFilterCommand = new AsyncActionCommand(_ => FocusFilterAsync(), state.Report);
        ClearFilterCommand = new RelayCommand(() => Filter = string.Empty, () => HasFilter);
        ToggleCloneCommand = new RelayCommand<RepositoryListClone>(clone => ToggleClone(clone));
        ToggleSectionCommand = new AsyncActionCommand(section => ToggleSectionAsync(section as RepositoryListSection), state.Report);
        OpenCloneCommand = new AsyncActionCommand(clone => OpenCloneAsync(clone as RepositoryListClone), state.Report);
        OpenWorktreeCommand = new AsyncActionCommand(worktree => OpenWorktreeAsync(worktree as RepositoryListWorktree), state.Report);

        Mode.PropertyChanged += OnChanged;
        Repository.PropertyChanged += OnChanged;
        Repository.Refreshed += OnRefreshed;
        _lists.Worktrees.PropertyChanged += OnChanged;
        Groups.PropertyChanged += OnChanged;
        _lists.Update();
        Rebuild();
    }

    /// <summary>Ctrl+E: the list shows expanded and the view puts the caret in the filter.</summary>
    public event EventHandler? FocusFilterRequested;

    public RepositoryListModeViewModel Mode { get; }

    public RepositoryListMenus Menus { get; }

    public RepositoryBarViewModel Repository => _lists.Repository;

    public RepositoryGroupsViewModel Groups => _lists.Groups;

    /// <summary>Case-insensitive text in a clone's name or folder, or a worktree's name, branch or folder.</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            if (SetField(ref _filter, value ?? string.Empty))
            {
                Raise(nameof(HasFilter));
                ClearFilterCommand.NotifyCanExecuteChanged();
                Rebuild();
            }
        }
    }

    public bool HasFilter => _filter.Length > 0;

    public IReadOnlyList<RepositoryListSection> Sections
    {
        get => _sections;
        private set
        {
            SetField(ref _sections, value);
            foreach (var name in new[] { nameof(CountText), nameof(NoMatches), nameof(NoMatchesText), nameof(IsEmpty) })
            {
                Raise(name);
            }
        }
    }

    /// <summary>Every clone, in list order, for the rail (folds and the filter do not apply).</summary>
    public IReadOnlyList<RepositoryRailItem> Rail
    {
        get => _rail;
        private set => SetField(ref _rail, value);
    }

    /// <summary>"10", or "3 of 10" while filtering.</summary>
    public string CountText => HasFilter
        ? $"{_sections.Sum(section => section.Clones.Count).ToString(CultureInfo.InvariantCulture)} of {_total.ToString(CultureInfo.InvariantCulture)}"
        : _total.ToString(CultureInfo.InvariantCulture);

    /// <summary>The filter hides every clone.</summary>
    public bool NoMatches => HasFilter && _sections.Count == 0;

    public string NoMatchesText => $"No repositories match “{_filter.Trim()}”";

    /// <summary>Nothing has been opened yet and no group holds anything.</summary>
    public bool IsEmpty => !HasFilter && _total == 0;

    /// <summary>Ctrl+E: shows the list expanded and asks the view to focus the filter.</summary>
    public AsyncActionCommand FocusFilterCommand { get; }

    /// <summary>The filter's clear button and Esc in the filter.</summary>
    public IRelayCommand ClearFilterCommand { get; }

    /// <summary>Parameter: a <see cref="RepositoryListClone"/>. Shows or hides its worktrees.</summary>
    public IRelayCommand<RepositoryListClone> ToggleCloneCommand { get; }

    /// <summary>Parameter: a <see cref="RepositoryListSection"/>. A group's fold is saved, as in the repository menu.</summary>
    public AsyncActionCommand ToggleSectionCommand { get; }

    /// <summary>Parameter: a <see cref="RepositoryListClone"/>. Opens it; on the open clone it shows or hides the worktrees instead.</summary>
    public AsyncActionCommand OpenCloneCommand { get; }

    /// <summary>Parameter: a <see cref="RepositoryListWorktree"/>. Opens it in this window.</summary>
    public AsyncActionCommand OpenWorktreeCommand { get; }

    private async Task FocusFilterAsync()
    {
        if (!Mode.IsExpanded)
        {
            await Mode.SetAsync(RepositoryListMode.Expanded);
        }

        FocusFilterRequested?.Invoke(this, EventArgs.Empty);
    }

    private Task ToggleClone(RepositoryListClone? clone)
    {
        if (clone is { HasWorktrees: true })
        {
            _unfolded[clone.Key] = !clone.IsExpanded;
            Rebuild();
        }

        return Task.CompletedTask;
    }

    private async Task ToggleSectionAsync(RepositoryListSection? section)
    {
        if (section?.Group is { } group)
        {
            await Groups.ToggleCommand.ExecuteAsync(group);
        }
        else if (section is not null)
        {
            _recentCollapsed = !_recentCollapsed;
            Rebuild();
        }
    }

    private Task OpenCloneAsync(RepositoryListClone? clone) => clone switch
    {
        { IsOpen: true } => ToggleClone(clone),
        { Member: { } member } => Groups.OpenCommand.ExecuteAsync(member),
        { IsMissing: false } => Repository.OpenRecentCommand.ExecuteAsync(clone.Path),
        _ => Task.CompletedTask
    };

    // The open clone's rows go through the sidebar's list, which offers clean up for a missing worktree.
    private Task OpenWorktreeAsync(RepositoryListWorktree? worktree) => worktree switch
    {
        null or { IsOpen: true } => Task.CompletedTask,
        { OfOpenClone: true } => _lists.Worktrees.OpenCommand.ExecuteAsync(worktree.Row),
        { IsMissing: false } => Repository.OpenRecentCommand.ExecuteAsync(worktree.Row.Path),
        _ => Task.CompletedTask
    };

    private void Rebuild()
    {
        var layout = RepositoryListLayout.For(
            Groups.Sections,
            (Repository.Recents.Prepend(Repository.ActiveRoot), _recentCollapsed),
            _clones,
            Menus.Decorate,
            (_filter.Trim(), key => _unfolded.TryGetValue(key, out var unfolded) ? unfolded : null));
        _total = layout.Total;
        Rail = layout.Rail;
        Sections = layout.Sections;
        ReadUnknownClones();
    }

    private void ReadUnknownClones()
    {
        var unread = _reading || !Mode.IsShown || !Repository.HasRepository ? [] : _clones.Unread(_rail.Select(item => item.Repository));
        if (unread.Count == 0)
        {
            return;
        }

        _reading = true;
        Background.Run(async () =>
        {
            var lists = await _clones.ReadAsync(unread);
            RunOnUiContext(() =>
            {
                _reading = false;
                _clones.Store(lists);
                if (!IsDisposed)
                {
                    Rebuild();
                }
            });
        }, _state.Report);
    }

    // The repository bar (recents, open root), the open clone's worktrees, the groups, and the mode: rebuild, or read what is new.
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RepositoryListModeViewModel.IsShown))
        {
            ReadUnknownClones();
        }
        else if (e.PropertyName is nameof(RepositoryBarViewModel.Recents) or nameof(RepositoryBarViewModel.ActiveRoot) or nameof(RepositoryBarViewModel.HasRepository)
                 or nameof(WorktreeListViewModel.Rows) or nameof(RepositoryGroupsViewModel.Sections))
        {
            Rebuild();
        }
    }

    // A worktree added in a terminal shows after F5 or on coming back to the window; rows keep what they show until then.
    private void OnRefreshed(object? sender, EventArgs e)
    {
        _clones.Forget();
        ReadUnknownClones();
    }

    protected override void OnDisposed()
    {
        Mode.PropertyChanged -= OnChanged;
        Repository.PropertyChanged -= OnChanged;
        Repository.Refreshed -= OnRefreshed;
        _lists.Worktrees.PropertyChanged -= OnChanged;
        Groups.PropertyChanged -= OnChanged;
        Mode.Dispose();
    }
}
