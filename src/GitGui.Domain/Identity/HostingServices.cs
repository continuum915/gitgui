namespace GitGui.Domain.Identity;

/// <summary>
/// Hosting services by the host Git really connects to ("GitHub" for github.com and ssh.github.com). An SSH host alias
/// named after its host (github.com-work) counts as that host.
/// </summary>
public static class HostingServices
{
    private static readonly (string Host, string Service)[] Known =
    [
        ("github.com", "GitHub"), ("ssh.github.com", "GitHub"),
        ("dev.azure.com", "Azure DevOps"), ("ssh.dev.azure.com", "Azure DevOps"), ("vs-ssh.visualstudio.com", "Azure DevOps"),
        ("gitlab.com", "GitLab"), ("altssh.gitlab.com", "GitLab"),
        ("bitbucket.org", "Bitbucket"), ("altssh.bitbucket.org", "Bitbucket"),
    ];

    /// <summary>The names the Identities page offers.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Known.Select(entry => entry.Service).Distinct()];

    /// <summary>"GitHub" for github.com; "Azure DevOps" for {org}.visualstudio.com too; null for a host it does not know.</summary>
    public static string? Name(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return null;
        }

        return host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase)
            ? "Azure DevOps"
            : Known.FirstOrDefault(entry => host.Equals(entry.Host, StringComparison.OrdinalIgnoreCase)
                || host.StartsWith(entry.Host + "-", StringComparison.OrdinalIgnoreCase)).Service;
    }

    /// <summary>The remote's service, by the host ssh resolves to first, then the URL's host.</summary>
    public static string? Of(RemoteIdentity remote) => Name(remote.Ssh?.HostName) ?? Name(remote.Url.Host);

    /// <summary>The service name, or the host itself when it is not a known service; what a saved route records.</summary>
    public static string NameOrHost(string host) => Name(host) ?? host;
}
