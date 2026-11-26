namespace GitGui.Domain.Git;

/// <summary>A multi-step Git operation that is paused inside the repository.</summary>
public enum GitOperationKind
{
    None,
    Merge,
    Rebase,
    CherryPick,
    Revert
}
