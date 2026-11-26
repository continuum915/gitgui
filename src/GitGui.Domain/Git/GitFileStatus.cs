namespace GitGui.Domain.Git;

public sealed record GitFileStatus(
    string Path,
    string? OriginalPath,
    GitFileState IndexState,
    GitFileState WorkTreeState,
    bool IsUnmerged)
{
    /// <summary>The index differs from HEAD for this path.</summary>
    public bool HasStagedChange =>
        !IsUnmerged && IndexState is not (GitFileState.Unmodified or GitFileState.Untracked or GitFileState.Ignored);

    /// <summary>The working tree differs from the index, including untracked files.</summary>
    public bool HasWorkingTreeChange =>
        !IsUnmerged && WorkTreeState is not (GitFileState.Unmodified or GitFileState.Ignored);

    public bool IsUntracked => WorkTreeState == GitFileState.Untracked;
}
