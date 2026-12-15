using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>
/// The repository list's right-click menus (also behind each row's "…"). Every row gets the same core: open, show the folder in
/// Explorer or a terminal, copy the path. The open clone adds what the sidebar's worktree section offered: add a worktree, clean
/// up missing ones, and per worktree compare and remove. Clones add the group actions of the repository menu.
/// </summary>
public sealed class RepositoryListMenus
{
    private const string Separator = "-";

    private readonly RepositoryMenuListsViewModel _lists;
    private readonly RepositoryListViewModel _list;

    public RepositoryListMenus(RepositoryMenuListsViewModel lists, RepositoryListViewModel list)
    {
        _lists = lists;
        _list = list;
        CopyPathCommand = new AsyncRelayCommand<string>(path => path is not null && CopyText is { } copy ? copy(path) : Task.CompletedTask);
    }

    /// <summary>Compare with a worktree, by path (the workspace's; set when the window is composed).</summary>
    public ICommand? CompareWithWorktree { get; set; }

    /// <summary>Puts text on the clipboard (set by the view, which can reach it).</summary>
    public Func<string, Task>? CopyText { get; set; }

    /// <summary>Parameter: a path. Copies it to the clipboard.</summary>
    public IAsyncRelayCommand<string> CopyPathCommand { get; }

    /// <summary>The clone's row with its menu, and each of its worktree rows with theirs.</summary>
    public RepositoryListClone Decorate(RepositoryListClone clone, string? group) => clone with
    {
        Menu = ForClone(clone, group),
        Worktrees = clone.Worktrees.Select(worktree => worktree with { Menu = ForWorktree(worktree) }).ToArray()
    };

    private IReadOnlyList<RepositoryGroupMenuItem> ForClone(RepositoryListClone clone, string? group)
    {
        var items = new List<RepositoryGroupMenuItem>();
        if (!clone.IsOpen)
        {
            items.Add(new RepositoryGroupMenuItem("Open", _list.OpenCloneCommand, clone) { AutomationName = $"Open {clone.Name}" });
        }

        if (!clone.IsMissing)
        {
            items.AddRange(Folder(clone.Key, clone.Name));
        }

        if (clone.IsOpen)
        {
            var worktrees = _lists.Worktrees;
            items.Add(new RepositoryGroupMenuItem(Separator));
            items.Add(new RepositoryGroupMenuItem("Add worktree…", worktrees.Actions.Add.ShowCommand) { AutomationName = $"Add a worktree to {clone.Name}" });
            if (worktrees.HasMissing)
            {
                items.Add(new RepositoryGroupMenuItem($"{worktrees.CleanUpLabel}…", worktrees.CleanUpCommand) { AutomationName = "Clean up missing worktrees" });
            }
        }

        var groups = _lists.Groups.Edit.MenuFor(clone.Member?.Path ?? clone.Path, group);
        if (groups.Count > 0)
        {
            items.Add(new RepositoryGroupMenuItem(Separator));
            items.AddRange(groups);
        }

        return items;
    }

    private IReadOnlyList<RepositoryGroupMenuItem> ForWorktree(RepositoryListWorktree worktree)
    {
        var row = worktree.Row;
        if (row.IsMissing)
        {
            // Only Git's record is left: the open clone can forget it; the path can still be copied.
            var cleanUp = new RepositoryGroupMenuItem("Clean up missing worktrees…", _lists.Worktrees.CleanUpCommand) { AutomationName = "Clean up missing worktrees" };
            return worktree.OfOpenClone ? [cleanUp, CopyPath(row.Path, row.Name)] : [CopyPath(row.Path, row.Name)];
        }

        var items = new List<RepositoryGroupMenuItem>();
        if (!row.IsOpen)
        {
            items.Add(new RepositoryGroupMenuItem("Open", _list.OpenWorktreeCommand, worktree) { AutomationName = $"Open worktree {row.Name}" });
        }

        items.AddRange(Folder(row.Path, row.Name));
        var manage = worktree.OfOpenClone ? Manage(row).ToArray() : [];
        if (manage.Length > 0)
        {
            items.Add(new RepositoryGroupMenuItem(Separator));
            items.AddRange(manage);
        }

        return items;
    }

    // What the sidebar's worktree rows offered: compare with another worktree of the open clone, and remove one.
    private IEnumerable<RepositoryGroupMenuItem> Manage(WorktreeRow row)
    {
        if (!row.IsOpen && row.CanCompare && CompareWithWorktree is { } compare)
        {
            yield return new RepositoryGroupMenuItem("Compare with this worktree", compare, row.Path) { AutomationName = $"Compare with worktree {row.Name}" };
        }

        if (row.CanRemove)
        {
            yield return new RepositoryGroupMenuItem("Remove worktree…", _lists.Worktrees.Actions.RemoveCommand, row) { AutomationName = $"Remove worktree {row.Name}" };
        }
    }

    private IEnumerable<RepositoryGroupMenuItem> Folder(string path, string name)
    {
        var folder = _lists.Repository.Folder;
        yield return new RepositoryGroupMenuItem("Open in Explorer", folder.OpenFolderInExplorerCommand, path) { AutomationName = $"Open {name} in Explorer" };
        yield return new RepositoryGroupMenuItem("Open in Terminal", folder.OpenFolderInTerminalCommand, path) { AutomationName = $"Open {name} in Terminal" };
        yield return CopyPath(path, name);
    }

    private RepositoryGroupMenuItem CopyPath(string path, string name) =>
        new("Copy path", CopyPathCommand, path) { AutomationName = $"Copy the path of {name}" };
}
