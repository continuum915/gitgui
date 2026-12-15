namespace GitGui.App.ViewModels;

/// <summary>
/// What the repository list shows for one filter: the sections with their matching clones, every clone for the rail, and how
/// many clones there are in all. Groups come first, as saved; then Recent, one row per clone outside every group.
/// </summary>
public sealed record RepositoryListLayout(IReadOnlyList<RepositoryListSection> Sections, IReadOnlyList<RepositoryRailItem> Rail, int Total)
{
    public const string RecentName = "Recent";

    /// <summary>
    /// Lays out <paramref name="groups"/> and <paramref name="recents"/> (paths, newest first, the open repository among them) for
    /// <paramref name="filter"/>'s query; its Unfolded gives the user's own fold of a clone by its key, if any. <paramref name="decorate"/>
    /// adds a clone's menus, given its group (null in Recent).
    /// </summary>
    public static RepositoryListLayout For(
        IEnumerable<RepositoryGroupSection> groups,
        (IEnumerable<string> Paths, bool Collapsed) recents,
        RepositoryClones clones,
        Func<RepositoryListClone, string?, RepositoryListClone> decorate,
        (string Query, Func<string, bool?> Unfolded) filter)
    {
        var sections = new List<RepositoryListSection>();
        var rail = new List<RepositoryRailItem>();
        var grouped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var members = group.Members.Select(member => decorate(clones.Build(member.Path, member.IsMissing, member), group.Name)).ToArray();
            grouped.UnionWith(members.Select(clone => clone.Key));
            Add(new RepositoryListSection(group.Name, group.Collapsed, members) { Group = group });
        }

        // One row per clone, its most recent path; grouped clones are listed in their group only.
        var recent = recents.Paths
            .Where(path => path.Length > 0 && !grouped.Contains(clones.KeyOf(path)))
            .GroupBy(clones.KeyOf, StringComparer.OrdinalIgnoreCase)
            .Select(clone => decorate(clones.Build(clone.First(), isMissing: false, member: null), null))
            .ToArray();
        Add(new RepositoryListSection(RecentName, recents.Collapsed, recent));
        return new RepositoryListLayout(sections, rail, rail.Count);

        void Add(RepositoryListSection section)
        {
            var later = rail.Count > 0;
            rail.AddRange(section.Clones.Select((clone, index) => new RepositoryRailItem(clone, later && index == 0)).ToArray());
            var shown = section.Clones
                .Select(clone => RepositoryListFilter.Apply(clone, filter.Query, filter.Unfolded(clone.Key)))
                .OfType<RepositoryListClone>()
                .ToArray();
            if (shown.Length > 0)
            {
                // While filtering every section with a match is open, so nothing found stays hidden.
                sections.Add(section with { Clones = shown, Collapsed = filter.Query.Length == 0 && section.Collapsed });
            }
        }
    }
}
