namespace GitGui.Domain.App;

/// <summary>
/// A named group of repositories in the repository menu. <paramref name="Paths"/> are clones (their main
/// worktree), or the path itself when Git could not say. A repository is in one group at most; missing folders stay until removed.
/// </summary>
public sealed record RepositoryGroup(string Name, IReadOnlyList<string> Paths)
{
    /// <summary>The group's section is folded in the repository menu.</summary>
    public bool Collapsed { get; init; }
}
