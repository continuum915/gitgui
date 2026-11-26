namespace GitGui.Application.Changes;

public enum FileAction
{
    Stage,
    Unstage
}

/// <summary>
/// A stage/unstage request bound to the session and snapshot revision the user was looking at.
/// The target is never read from editable input at execution time.
/// </summary>
public sealed record FileActionRequest(
    Guid SessionId,
    int Revision,
    FileAction Action,
    IReadOnlyList<string> Paths);
