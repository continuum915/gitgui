using GitGui.Application.Preferences;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Which clone each repository path belongs to, and its worktrees, for the repository list. The open clone's worktrees come from
/// the sidebar's list; other clones' are read from Git (<see cref="ReadAsync"/>) and kept until read again. A clone is known by its
/// main worktree; until Git has said, by the path itself.
/// </summary>
public sealed class RepositoryClones
{
    private readonly RepositoryBarViewModel _repository;
    private readonly WorktreeListViewModel _worktrees;
    private readonly Dictionary<string, IReadOnlyList<GitWorktree>> _lists = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _read = new(StringComparer.OrdinalIgnoreCase);

    public RepositoryClones(RepositoryBarViewModel repository, WorktreeListViewModel worktrees)
    {
        _repository = repository;
        _worktrees = worktrees;
    }

    /// <summary>The clone <paramref name="path"/> belongs to: its main worktree, normalized.</summary>
    public string KeyOf(string path)
    {
        if (IsOpen(path))
        {
            return Normalize(_worktrees.Rows.FirstOrDefault(row => row.IsMain)?.Path ?? _repository.ActiveRoot);
        }

        return _lists.TryGetValue(Normalize(path), out var list) && list.FirstOrDefault(worktree => worktree.IsMain) is { } main
            ? Normalize(main.Path)
            : Normalize(path);
    }

    /// <summary><paramref name="path"/> is the open repository or one of the open clone's worktrees.</summary>
    public bool IsOpen(string path)
    {
        var root = _repository.ActiveRoot;
        return root.Length > 0 && (Same(path, root) || _worktrees.Rows.Any(row => Same(row.Path, path)));
    }

    /// <summary>The clone <paramref name="path"/> belongs to, with every worktree it is known to have.</summary>
    public RepositoryListClone Build(string path, bool isMissing, RepositoryGroupMemberRow? member)
    {
        var key = KeyOf(path);
        var isOpen = IsOpen(path);
        var rows = isOpen ? _worktrees.Rows : OtherRows(path);
        var open = rows.FirstOrDefault(row => row.IsOpen);
        var worktrees = rows.Select(row => new RepositoryListWorktree(row, [], []) { OfOpenClone = isOpen }).ToArray();
        return new RepositoryListClone(key, path, RepositoryGroupText.FolderName(key))
        {
            Color = isOpen ? 0 : ColorOf(key),
            IsOpen = isOpen,
            IsMissing = isMissing,
            Worktrees = worktrees,
            WorktreeCount = Math.Max(1, worktrees.Length),
            OpenWorktree = open is { IsMain: false } ? open.Name : string.Empty,
            Member = member
        };
    }

    /// <summary>The paths of <paramref name="clones"/> whose worktrees have not been read since the last <see cref="Forget"/>.</summary>
    public IReadOnlyList<string> Unread(IEnumerable<RepositoryListClone> clones) =>
        clones.Where(clone => !clone.IsOpen && !clone.IsMissing && !_read.Contains(Normalize(clone.Path))).Select(clone => clone.Path).ToArray();

    /// <summary>Reads each path's clone from Git, one after another; null for a path Git cannot read.</summary>
    public async Task<IReadOnlyList<(string Path, IReadOnlyList<GitWorktree>? Worktrees)>> ReadAsync(IReadOnlyList<string> paths)
    {
        var lists = new List<(string, IReadOnlyList<GitWorktree>?)>();
        foreach (var path in paths)
        {
            lists.Add((path, await _worktrees.ListOfAsync(path)));
        }

        return lists;
    }

    /// <summary>Keeps what <see cref="ReadAsync"/> found, replacing what was known of those clones.</summary>
    public void Store(IEnumerable<(string Path, IReadOnlyList<GitWorktree>? Worktrees)> lists)
    {
        foreach (var (path, list) in lists)
        {
            _read.Add(Normalize(path));
            if (_lists.TryGetValue(Normalize(path), out var stale))
            {
                foreach (var gone in _lists.Where(entry => ReferenceEquals(entry.Value, stale)).Select(entry => entry.Key).ToArray())
                {
                    _lists.Remove(gone);
                }
            }

            foreach (var worktree in list ?? [])
            {
                _lists[Normalize(worktree.Path)] = list!;
                _read.Add(Normalize(worktree.Path));
            }

            if (list is { Count: > 0 })
            {
                _lists[Normalize(path)] = list;
            }
        }
    }

    /// <summary>Every clone is read again on the next <see cref="Unread"/>; what is known stays shown until then.</summary>
    public void Forget() => _read.Clear();

    private IReadOnlyList<WorktreeRow> OtherRows(string path)
    {
        if (!_lists.TryGetValue(Normalize(path), out var list))
        {
            return [];
        }

        var main = list.FirstOrDefault(worktree => worktree.IsMain)?.Path;
        return list
            .Select(worktree => new WorktreeRow(worktree, main, isOpen: false))
            .OrderByDescending(row => row.IsMain)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    // Clone colours 1–5 by a stable hash of the clone (string.GetHashCode changes between runs); 0 stays the open clone's.
    private static int ColorOf(string key)
    {
        var hash = 2166136261u;
        foreach (var character in key.ToUpperInvariant())
        {
            hash = (hash ^ character) * 16777619u;
        }

        return 1 + (int)(hash % 5u);
    }

    private static bool Same(string left, string right) => string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');
}
