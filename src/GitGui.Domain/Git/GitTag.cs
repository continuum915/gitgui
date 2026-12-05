namespace GitGui.Domain.Git;

/// <summary>One tag of <c>refs/tags</c>.</summary>
/// <param name="Name">The tag's name, without <c>refs/tags/</c>.</param>
/// <param name="CommitId">The commit it points at (through the tag object, for an annotated tag).</param>
/// <param name="IsAnnotated">An annotated tag (<c>git tag -a</c>, its own object with a message), not a lightweight one.</param>
/// <param name="Date">When the tag was made (annotated) or the commit's date (lightweight); null when Git gave none.</param>
public sealed record GitTag(string Name, string CommitId, bool IsAnnotated, DateTimeOffset? Date)
{
    /// <summary>The full ref, <c>refs/tags/v1.0</c>.</summary>
    public string Ref => $"refs/tags/{Name}";

    public string ShortId => CommitId.Length <= 8 ? CommitId : CommitId[..8];
}
