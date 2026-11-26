namespace GitGui.Domain.Git;

/// <summary>Rules for renaming a local branch.</summary>
public static class BranchRename
{
    /// <summary>
    /// Only the letter case changes ("Feature" to "feature"). On a case-insensitive file system Git sees the old loose
    /// ref as the new name, so such a rename needs <c>-M</c>; any other rename never does (it would overwrite a branch).
    /// </summary>
    public static bool IsCaseOnly(string oldName, string newName) =>
        !string.Equals(oldName, newName, StringComparison.Ordinal)
        && string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The readable command the dialog shows: <c>git branch -m -- old new</c> (<c>-M</c> when <paramref name="caseOnly"/>).</summary>
    public static string Command(string oldName, string newName, bool caseOnly) =>
        $"git branch {(caseOnly ? "-M" : "-m")} -- {oldName} {newName}";
}
