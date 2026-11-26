using GitGui.Domain.Git;

namespace GitGui.Application.Remote;

/// <summary>Wording shared by the fetch, pull and push results (design §11).</summary>
public static class RemoteText
{
    /// <summary>
    /// The remote a branch talks to: the configured remote that prefixes its upstream (remote names may contain '/',
    /// so the longest match wins), else "origin" when it exists, else the only remote.
    /// </summary>
    public static string RemoteOf(GitRepositoryBranchStatus branch, IReadOnlyList<string> remotes)
    {
        var fromUpstream = branch.Upstream is { } upstream
            ? remotes.Where(name => upstream.StartsWith(name + "/", StringComparison.Ordinal)).OrderByDescending(name => name.Length).FirstOrDefault()
            : null;
        return fromUpstream ?? (remotes.Contains("origin") ? "origin" : remotes.FirstOrDefault() ?? "the remote");
    }

    public static string Count(int count, string singular, string plural) => count == 1 ? $"1 {singular}" : $"{count} {plural}";
}
