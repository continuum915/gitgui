namespace GitGui.Infrastructure.Git;

/// <summary>Reads <c>git remote -v</c>, whose URLs are the ones Git really uses (after <c>pushurl</c>,
/// <c>insteadOf</c> and <c>pushInsteadOf</c>), unlike the raw <c>remote.*.url</c> settings.</summary>
public static class RemoteList
{
    private const string PushSuffix = " (push)";

    /// <summary>
    /// Each remote's push URL, in Git's order: lines <c>name&lt;TAB&gt;url (push)</c>. A remote with several push URLs
    /// keeps the first.
    /// </summary>
    public static IReadOnlyList<(string Name, string Url)> PushUrls(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.EndsWith(PushSuffix, StringComparison.Ordinal) && line.Contains('\t'))
            .Select(line => line[..^PushSuffix.Length].Split('\t', 2))
            .Select(parts => (Name: parts[0], Url: parts[1]))
            .DistinctBy(remote => remote.Name, StringComparer.Ordinal)
            .ToArray();
}
