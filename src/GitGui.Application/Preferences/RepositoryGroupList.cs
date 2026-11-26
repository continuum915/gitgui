using GitGui.Domain.App;

namespace GitGui.Application.Preferences;

/// <summary>The groups after a rule ran, or the unchanged groups and why the change was refused.</summary>
public sealed record RepositoryGroupChange(IReadOnlyList<RepositoryGroup> Groups, string? Refusal = null)
{
    public bool IsRefused => Refusal is not null;

    public static RepositoryGroupChange Refused(IReadOnlyList<RepositoryGroup> groups, string refusal) => new(groups, refusal);
}

/// <summary>
/// Pure repository-group rules: a repository is in one group, so adding it to another moves
/// it; groups and members are sorted by name ignoring case; missing folders are never removed. Paths compare as recents do.
/// </summary>
public static class RepositoryGroupList
{
    public const int GroupLimit = 50;
    public const int PathLimit = 500;

    private static StringComparer Paths => RecentRepositoryList.Comparer;

    private static StringComparer Names => StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Repairs groups read from disk: trims names and drops empty ones, merges groups whose names differ only in case, keeps the first
    /// of duplicate paths, and sorts. Nothing is dropped for being missing or over a limit.
    /// </summary>
    public static IReadOnlyList<RepositoryGroup> Normalize(IEnumerable<RepositoryGroup> groups)
    {
        var seen = new HashSet<string>(Paths);
        var merged = new List<RepositoryGroup>();
        foreach (var group in groups.Where(group => !string.IsNullOrWhiteSpace(group.Name)))
        {
            var name = group.Name.Trim();
            var paths = group.Paths.Where(path => !string.IsNullOrWhiteSpace(path) && seen.Add(path)).ToArray();
            var index = merged.FindIndex(existing => Names.Equals(existing.Name, name));
            if (index < 0)
            {
                merged.Add(new RepositoryGroup(name, paths) { Collapsed = group.Collapsed });
            }
            else
            {
                merged[index] = merged[index] with { Paths = [.. merged[index].Paths, .. paths] };
            }
        }

        return Sorted(merged);
    }

    /// <summary>The group <paramref name="path"/> is in, if any.</summary>
    public static RepositoryGroup? GroupOf(IEnumerable<RepositoryGroup> groups, string path) =>
        groups.FirstOrDefault(group => group.Paths.Contains(path, Paths));

    /// <summary>Adds <paramref name="path"/> to an existing group, moving it out of any other.</summary>
    public static RepositoryGroupChange Add(IReadOnlyList<RepositoryGroup> groups, string groupName, string path)
    {
        var target = Find(groups, groupName);
        if (target is null)
        {
            return RepositoryGroupChange.Refused(groups, RepositoryGroupText.Gone(groupName));
        }

        if (GroupOf(groups, path) is null && PathCount(groups) >= PathLimit)
        {
            return RepositoryGroupChange.Refused(groups, RepositoryGroupText.TooManyPaths);
        }

        return new(Sorted(Without(groups, path).Select(group => group.Name == target.Name ? group with { Paths = [.. group.Paths, path] } : group)));
    }

    /// <summary>Creates a group, with <paramref name="path"/> in it (moved out of any other group) when one is given.</summary>
    public static RepositoryGroupChange Create(IReadOnlyList<RepositoryGroup> groups, string name, string? path)
    {
        var refusal = RepositoryGroupText.NameProblem(groups, name)
            ?? (groups.Count >= GroupLimit ? RepositoryGroupText.TooManyGroups : null)
            ?? (path is not null && GroupOf(groups, path) is null && PathCount(groups) >= PathLimit ? RepositoryGroupText.TooManyPaths : null);
        if (refusal is not null)
        {
            return RepositoryGroupChange.Refused(groups, refusal);
        }

        var created = new RepositoryGroup(name.Trim(), path is null ? [] : [path]);
        return new(Sorted(Without(groups, path).Append(created)));
    }

    /// <summary>Takes <paramref name="path"/> out of its group. Nothing on disk changes.</summary>
    public static RepositoryGroupChange Remove(IReadOnlyList<RepositoryGroup> groups, string path) => new(Sorted(Without(groups, path)));

    /// <summary>Renames a group under the same name rules as a new one; a change of case alone is allowed.</summary>
    public static RepositoryGroupChange Rename(IReadOnlyList<RepositoryGroup> groups, string name, string newName)
    {
        var target = Find(groups, name);
        var refusal = target is null ? RepositoryGroupText.Gone(name) : RepositoryGroupText.NameProblem(groups, newName, target.Name);
        return refusal is not null
            ? RepositoryGroupChange.Refused(groups, refusal)
            : new(Sorted(groups.Select(group => group == target ? group with { Name = newName.Trim() } : group)));
    }

    /// <summary>Deletes the group; its repositories are only taken out of it.</summary>
    public static RepositoryGroupChange Delete(IReadOnlyList<RepositoryGroup> groups, string name) =>
        new(Sorted(groups.Where(group => !Names.Equals(group.Name, name))));

    public static RepositoryGroupChange SetCollapsed(IReadOnlyList<RepositoryGroup> groups, string name, bool collapsed) =>
        new(Sorted(groups.Select(group => Names.Equals(group.Name, name) ? group with { Collapsed = collapsed } : group)));

    private static RepositoryGroup? Find(IEnumerable<RepositoryGroup> groups, string name) =>
        groups.FirstOrDefault(group => Names.Equals(group.Name, name.Trim()));

    private static int PathCount(IEnumerable<RepositoryGroup> groups) => groups.Sum(group => group.Paths.Count);

    private static IEnumerable<RepositoryGroup> Without(IEnumerable<RepositoryGroup> groups, string? path) =>
        path is null ? groups : groups.Select(group => group with { Paths = group.Paths.Where(member => !Paths.Equals(member, path)).ToArray() });

    private static IReadOnlyList<RepositoryGroup> Sorted(IEnumerable<RepositoryGroup> groups) =>
        groups
            .Select(group => group with { Paths = group.Paths.OrderBy(RepositoryGroupText.FolderName, Names).ThenBy(path => path, Names).ToArray() })
            .OrderBy(group => group.Name, Names)
            .ToArray();
}
