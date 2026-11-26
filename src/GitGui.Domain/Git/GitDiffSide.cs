namespace GitGui.Domain.Git;

/// <summary>Which comparison a diff shows.</summary>
public enum GitDiffSide
{
    /// <summary>HEAD compared with the index.</summary>
    Staged,

    /// <summary>The index compared with files on disk.</summary>
    WorkingTree,

    /// <summary>An untracked file compared with nothing.</summary>
    Untracked,

    /// <summary>HEAD compared with the file on disk: staged and unstaged changes together (file history's top row).</summary>
    Uncommitted
}
