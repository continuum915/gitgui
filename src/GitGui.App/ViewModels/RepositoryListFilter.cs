using GitGui.App.Palette;

namespace GitGui.App.ViewModels;

/// <summary>
/// The repository list's filter: case-insensitive text in a clone's name or folder, or in a worktree's name, branch or folder.
/// A clone found only through a worktree unfolds to show it and lists only the worktrees that matched.
/// </summary>
public static class RepositoryListFilter
{
    /// <summary>
    /// <paramref name="clone"/> as the list shows it for <paramref name="query"/> (trimmed; empty shows everything), or null when
    /// nothing in it matches. <paramref name="unfolded"/> is the user's own fold for the clone, if they set one.
    /// </summary>
    public static RepositoryListClone? Apply(RepositoryListClone clone, string query, bool? unfolded)
    {
        if (query.Length == 0)
        {
            return Folded(clone, clone.HasWorktrees && unfolded == true);
        }

        var nameMatch = Find(clone.Name, query);
        var cloneHit = nameMatch.Count > 0 || Contains(clone.Path, query) || Contains(clone.Key, query);
        var worktrees = Matched(clone.Worktrees, query);
        var hits = worktrees.Where(worktree => IsHit(worktree, query)).ToArray();
        if (!cloneHit && hits.Length == 0)
        {
            return null;
        }

        var found = !cloneHit && hits.Any(worktree => !worktree.IsMain);
        return Folded(clone with { NameMatch = nameMatch, Worktrees = cloneHit ? worktrees : hits }, clone.HasWorktrees && (unfolded ?? found));
    }

    /// <summary>Where <paramref name="query"/> first occurs in <paramref name="text"/>, ignoring case.</summary>
    public static IReadOnlyList<MatchRange> Find(string text, string query)
    {
        var at = query.Length == 0 ? -1 : text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? [] : [new MatchRange(at, query.Length)];
    }

    private static RepositoryListWorktree[] Matched(IEnumerable<RepositoryListWorktree> worktrees, string query) =>
        worktrees.Select(worktree => worktree with { NameMatch = Find(worktree.Name, query), BranchMatch = Find(worktree.Branch, query) }).ToArray();

    private static bool IsHit(RepositoryListWorktree worktree, string query) =>
        worktree.NameMatch.Count > 0 || worktree.BranchMatch.Count > 0 || Contains(worktree.Row.Path, query);

    // Unfolded, the open worktree shows as its own row, so the "› name" beside the clone goes.
    private static RepositoryListClone Folded(RepositoryListClone clone, bool unfolded) =>
        clone with { IsExpanded = unfolded, OpenWorktree = unfolded ? string.Empty : clone.OpenWorktree };

    private static bool Contains(string text, string query) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
}
