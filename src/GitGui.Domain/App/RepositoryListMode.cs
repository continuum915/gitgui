namespace GitGui.Domain.App;

/// <summary>How the repository list at the window's left edge shows.</summary>
public enum RepositoryListMode
{
    /// <summary>The full list: filter, groups, recent repositories and their worktrees.</summary>
    Expanded,

    /// <summary>A narrow strip of clone initials.</summary>
    Rail,

    /// <summary>Not shown.</summary>
    Hidden
}
