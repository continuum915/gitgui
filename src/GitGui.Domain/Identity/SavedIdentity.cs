namespace GitGui.Domain.Identity;

/// <summary>
/// An identity the user keeps in preferences: a label, the
/// author it commits as, and per hosting service how it reaches that service. Example: "hubot", hubot,
/// its noreply address, GitHub via the host alias github.com-hubot.
/// </summary>
public sealed record SavedIdentity(string Label, string AuthorName, string AuthorEmail, IReadOnlyList<IdentityRoute> Routes);

/// <summary>
/// How an identity reaches one hosting service: an SSH host alias from <c>~/.ssh/config</c> (which picks the key), or the
/// user name an HTTPS URL carries or a stored login has. <see cref="Service"/> is a <see cref="HostingServices"/> name, or a
/// host name for a service the app does not know.
/// </summary>
public sealed record IdentityRoute(string Service, string? SshHostAlias, string? HttpsUserName)
{
    /// <summary>"GitHub via github.com-hubot", "Azure DevOps as octocat".</summary>
    public override string ToString() => string.IsNullOrWhiteSpace(SshHostAlias) ? $"{Service} as {HttpsUserName}" : $"{Service} via {SshHostAlias}";
}
