namespace GitGui.Domain.Git;

/// <summary>A file changed by a commit, compared with its first parent (or the empty tree for a root commit).</summary>
public sealed record GitCommitFile(string Path, string? OriginalPath, GitFileState State)
{
    /// <summary>Lines added, or null when unknown (a binary file, or counts not read).</summary>
    public int? Added { get; init; }

    /// <summary>Lines removed, or null when unknown.</summary>
    public int? Deleted { get; init; }
}
