using GitGui.Domain.App;

namespace GitGui.Application.Preferences;

/// <summary>Repository-group names and the texts of refused changes, shared by the rules and the group dialogs.</summary>
public static class RepositoryGroupText
{
    public static string TooManyGroups => $"There can be at most {RepositoryGroupList.GroupLimit} groups. Delete a group first.";

    public static string TooManyPaths => $"Groups can hold at most {RepositoryGroupList.PathLimit} repositories in all. Remove one from a group first.";

    public static string Gone(string name) => $"The group {name} no longer exists.";

    /// <summary>
    /// Why <paramref name="name"/> cannot be used: empty once trimmed, or in use ignoring case. <paramref name="renaming"/> is the group
    /// being renamed, whose own name stays allowed (so a change of case is a rename).
    /// </summary>
    public static string? NameProblem(IEnumerable<RepositoryGroup> groups, string? name, string? renaming = null)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            return "Enter a name for the group.";
        }

        var taken = groups.FirstOrDefault(group =>
            string.Equals(group.Name, trimmed, StringComparison.OrdinalIgnoreCase) && !string.Equals(group.Name, renaming, StringComparison.OrdinalIgnoreCase));
        return taken is null ? null : $"A group named {taken.Name} already exists";
    }

    /// <summary>The last folder in the path (the path itself for a drive root), as the repository menu shows it.</summary>
    public static string FolderName(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var name = trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Length > 0 ? name : path;
    }
}
