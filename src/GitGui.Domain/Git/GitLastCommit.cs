namespace GitGui.Domain.Git;

/// <summary>The commit HEAD points at, as amend needs it: its id, its message split into summary and body, and when it was made.</summary>
public sealed record GitLastCommit(string Id, string Summary, string Body, DateTimeOffset Date)
{
    public string ShortId => Id[..Math.Min(7, Id.Length)];

    /// <summary>Splits a raw commit message: the first line is the summary, the rest (trimmed) the body.</summary>
    public static (string Summary, string Body) SplitMessage(string message)
    {
        var text = message.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var newline = text.IndexOf('\n');
        return newline < 0 ? (text, string.Empty) : (text[..newline].Trim(), text[(newline + 1)..].Trim());
    }
}

/// <summary>What the Amend checkbox shows: the last commit, and the remote branches that already have it (pushed when not empty).</summary>
public sealed record GitAmendInfo(GitLastCommit Commit, IReadOnlyList<string> RemoteBranches)
{
    public bool IsPushed => RemoteBranches.Count > 0;
}
