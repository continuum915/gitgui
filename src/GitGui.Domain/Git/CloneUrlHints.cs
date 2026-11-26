namespace GitGui.Domain.Git;

/// <summary>Why a pasted URL cannot be cloned as it is (a sentence without its full stop), and the clone URL to use instead.</summary>
public sealed record CloneUrlHint(string Reason, string Suggested);

/// <summary>
/// Spots Azure DevOps browser addresses pasted as clone URLs. A project page (https://dev.azure.com/org/project) is not a
/// repository: repositories live under /_git/{name}, and a new project's first repository is named after the project.
/// A page inside a repository (a file view, a pull request) clones only from the part up to the repository name.
/// </summary>
public static class CloneUrlHints
{
    private const string GitSegment = "_git";

    private const string ProjectPage = "This is an Azure DevOps project page, not a repository";

    private const string RepositoryPage = "This is a page inside the repository, not its clone URL";

    public static CloneUrlHint? For(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        var project = ProjectIndex(uri.Host);
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return project < 0 || segments.Length <= project ? null : Hint(uri, segments, project);
    }

    /// <summary>Where the project sits in the path: after the organisation on dev.azure.com, first on {org}.visualstudio.com.</summary>
    private static int ProjectIndex(string host) =>
        host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase) ? 1
        : host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase) ? 0
        : -1;

    private static CloneUrlHint? Hint(Uri uri, string[] segments, int project)
    {
        var git = Array.FindIndex(segments, segment => segment.Equals(GitSegment, StringComparison.OrdinalIgnoreCase));
        if (git < 0 || git == segments.Length - 1)
        {
            // No repository named: suggest the one named after the project (unless the "project" is itself an _ page).
            return segments[project].StartsWith('_') ? null
                : new CloneUrlHint(ProjectPage, Build(uri, [.. segments[..(project + 1)], GitSegment, segments[project]]));
        }

        var repository = segments[..(git + 2)];
        return repository.Length == segments.Length && uri.Query.Length == 0 && uri.Fragment.Length == 0
            ? null
            : new CloneUrlHint(RepositoryPage, Build(uri, repository));
    }

    private static string Build(Uri uri, IEnumerable<string> segments) =>
        uri.GetLeftPart(UriPartial.Authority) + "/" + string.Join('/', segments);
}
