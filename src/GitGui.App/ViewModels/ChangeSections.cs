using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>Splits a snapshot into the sections the workspace shows. Pure and presentation-only.</summary>
public static class ChangeSections
{
    public static IReadOnlyList<GitFileStatus> Working(RepositorySnapshot? snapshot) =>
        snapshot?.Status.Files.Where(file => file.HasWorkingTreeChange).ToArray() ?? [];

    public static IReadOnlyList<GitFileStatus> Staged(RepositorySnapshot? snapshot) =>
        snapshot?.Status.Files.Where(file => file.HasStagedChange).ToArray() ?? [];

    public static IReadOnlyList<GitFileStatus> Conflicts(RepositorySnapshot? snapshot) =>
        snapshot?.Status.Files.Where(file => file.IsUnmerged).ToArray() ?? [];

    /// <summary>Changed files for the Changes tab and sidebar row (a file staged and unstaged counts once); empty for none.</summary>
    public static string CountText(IEnumerable<ChangeEntryViewModel> entries) =>
        entries.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).Count() is var count and > 0
            ? count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty;

    /// <summary>The repository is open and has nothing to list: the pane shows "No local changes".</summary>
    public static bool IsClean(RepositorySnapshot? snapshot) =>
        snapshot is not null && !snapshot.Status.Files.Any(file => file.IsUnmerged || file.HasStagedChange || file.HasWorkingTreeChange);

    /// <summary>The conflicted file after (or before) <paramref name="current"/>, wrapping around; the first or last when none is selected.</summary>
    public static ChangeEntryViewModel? NextConflict(IReadOnlyList<ChangeEntryViewModel> conflicts, ChangeEntryViewModel? current, bool forward)
    {
        if (conflicts.Count == 0)
        {
            return null;
        }

        var at = current is { Section: ChangeSection.Conflict } ? conflicts.ToList().IndexOf(current) : -1;
        return at < 0
            ? conflicts[forward ? 0 : conflicts.Count - 1]
            : conflicts[(at + (forward ? 1 : -1) + conflicts.Count) % conflicts.Count];
    }

    /// <summary>
    /// Keep reviewing the same file after the lists are rebuilt: prefer the same section, otherwise follow it across
    /// (stage/unstage, or a conflict that was resolved). A conflicted file stays selected across a refresh too.
    /// </summary>
    public static ChangeEntryViewModel? Reselect(
        ChangeEntryViewModel? previous,
        IReadOnlyList<ChangeEntryViewModel> working,
        IReadOnlyList<ChangeEntryViewModel> staged,
        IReadOnlyList<ChangeEntryViewModel> conflicts)
    {
        if (previous is null)
        {
            return null;
        }

        IReadOnlyList<ChangeEntryViewModel>[] order = previous.Section switch
        {
            ChangeSection.Staged => [staged, working, conflicts],
            ChangeSection.Conflict => [conflicts, staged, working],
            _ => [working, staged, conflicts]
        };
        return order.SelectMany(list => list).FirstOrDefault(entry => entry.Path == previous.Path);
    }
}
