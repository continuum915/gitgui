namespace GitGui.App.ViewModels;

/// <summary>
/// Folds the recent-repository list by clone: entries of the open clone are left out (its worktrees
/// are listed as a group), and several entries of another clone become one row, its most recent. A path's clone is its main
/// worktree, learned once from Git and cached; until then each path is its own clone. Clones in a repository group are left out
/// too, so nothing is listed twice.
/// </summary>
public sealed class RecentClones
{
    private readonly Dictionary<string, string> _mainOf = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<RecentRepositoryRow> Fold(IEnumerable<string> recents, string activeRoot, IReadOnlyList<WorktreeRow> openClone, IEnumerable<string>? grouped = null)
    {
        var openKey = OpenKey(activeRoot, openClone);
        var shown = openClone.Select(row => Normalize(row.Path)).Append(Normalize(activeRoot)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groupedKeys = (grouped ?? []).Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return recents
            .Where(path => !shown.Contains(Normalize(path)) && !string.Equals(Key(path), openKey, StringComparison.OrdinalIgnoreCase) && !groupedKeys.Contains(Key(path)))
            .GroupBy(Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RecentRepositoryRow(group.First()))
            .ToArray();
    }

    /// <summary><paramref name="path"/> is the open clone, or one of its worktrees.</summary>
    public bool IsOpenClone(string path, string activeRoot, IReadOnlyList<WorktreeRow> openClone) =>
        activeRoot.Length > 0 && (string.Equals(Key(path), OpenKey(activeRoot, openClone), StringComparison.OrdinalIgnoreCase)
            || openClone.Any(row => string.Equals(Normalize(row.Path), Normalize(path), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Recent paths whose clone is not known yet.</summary>
    public IReadOnlyList<string> Unknown(IEnumerable<string> recents) => recents.Where(path => !_mainOf.ContainsKey(Normalize(path))).ToArray();

    /// <summary>Records the clone of <paramref name="path"/>: its main worktree, or the path itself when Git could not say.</summary>
    public void Learn(string path, string? mainWorktree) => _mainOf[Normalize(path)] = Normalize(mainWorktree ?? path);

    private string OpenKey(string activeRoot, IReadOnlyList<WorktreeRow> openClone) => Key(openClone.FirstOrDefault(row => row.IsMain)?.Path ?? activeRoot);

    private string Key(string path) => _mainOf.TryGetValue(Normalize(path), out var main) ? main : Normalize(path);

    private static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');
}
