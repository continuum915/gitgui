using System.ComponentModel;
using GitGui.App.Commands;

namespace GitGui.App.ViewModels;

/// <summary>
/// The repository menu's lists below the open clone: the group sections, then the recent
/// repositories folded by clone (<see cref="RecentClones"/>), leaving out the open clone and every grouped clone. A recent path's
/// clone is learned from Git once, in the background.
/// </summary>
public sealed class RepositoryMenuListsViewModel : ViewModelBase
{
    private readonly OperationStateViewModel _state;
    private readonly RecentClones _clones = new();
    private bool _learning;
    private IReadOnlyList<RecentRepositoryRow> _recents = Array.Empty<RecentRepositoryRow>();

    public RepositoryMenuListsViewModel(RepositoryBarViewModel repository, WorktreeListViewModel worktrees, OperationStateViewModel state, RepositoryGroupsViewModel groups)
    {
        Repository = repository;
        Worktrees = worktrees;
        Groups = groups;
        _state = state;
        Repository.PropertyChanged += OnRepositoryChanged;
        Worktrees.PropertyChanged += OnWorktreesChanged;
        Groups.Changed += OnGroupsChanged;
    }

    public RepositoryBarViewModel Repository { get; }

    /// <summary>The open clone's worktrees (owned by the sidebar's lists; the menu only shows them).</summary>
    public WorktreeListViewModel Worktrees { get; }

    public RepositoryGroupsViewModel Groups { get; }

    /// <summary>Recent repositories other than the open clone and grouped clones, newest first, one row per clone.</summary>
    public IReadOnlyList<RecentRepositoryRow> Recents
    {
        get => _recents;
        private set
        {
            if (SetField(ref _recents, value))
            {
                Raise(nameof(HasRecents));
            }
        }
    }

    public bool HasRecents => _recents.Count > 0;

    /// <summary>Rebuilds the groups (open marker, missing folders) and the recents; run when the menu opens and when what they show changes.</summary>
    public void Update()
    {
        Groups.Show(path => _clones.IsOpenClone(path, Repository.ActiveRoot, Worktrees.Rows));
        UpdateRecents();
    }

    // Shown at once by path; refined once Git has said which clone each recent entry belongs to.
    private void UpdateRecents()
    {
        Recents = _clones.Fold(Repository.Recents, Repository.ActiveRoot, Worktrees.Rows, Groups.GroupedPaths)
            .Select(row => row with { Menu = Groups.Edit.MenuFor(row.Path, null) })
            .ToArray();
        var unknown = _clones.Unknown(Repository.Recents);
        if (unknown.Count > 0 && !_learning && Repository.HasRepository)
        {
            _learning = true;
            Background.Run(() => LearnAsync(unknown), _state.Report);
        }
    }

    private async Task LearnAsync(IReadOnlyList<string> paths)
    {
        var mains = new List<(string Path, string? Main)>();
        foreach (var path in paths)
        {
            mains.Add((path, await Worktrees.MainWorktreeOfAsync(path)));
        }

        RunOnUiContext(() =>
        {
            foreach (var (path, main) in mains)
            {
                _clones.Learn(path, main);
            }

            _learning = false;
            Update();
        });
    }

    private void OnRepositoryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RepositoryBarViewModel.Recents) or nameof(RepositoryBarViewModel.ActiveRoot))
        {
            Update();
        }
    }

    private void OnWorktreesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorktreeListViewModel.Rows))
        {
            Update();
        }
    }

    private void OnGroupsChanged(object? sender, EventArgs e) => UpdateRecents();

    protected override void OnDisposed()
    {
        Repository.PropertyChanged -= OnRepositoryChanged;
        Worktrees.PropertyChanged -= OnWorktreesChanged;
        Groups.Changed -= OnGroupsChanged;
    }
}
