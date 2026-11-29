using GitGui.Domain.Identity;

namespace GitGui.Domain.Hosting;

/// <summary>
/// A saved identity's way into a hosting service whose repositories the app can list. A repository chosen through it is
/// cloned the same way: over the identity's SSH host alias (which picks its key), or over HTTPS as its user.
/// </summary>
public sealed record HostingAccount(string Label, IdentityRoute Route)
{
    /// <summary>The services the app can list repositories for.</summary>
    public static IReadOnlyList<string> Services { get; } = ["GitHub"];

    /// <summary>The host Git and the credential helper use for the service's HTTPS URLs.</summary>
    public const string GitHubHost = "github.com";

    public bool UsesSsh => !string.IsNullOrWhiteSpace(Route.SshHostAlias);

    /// <summary>"continuum · GitHub via github.com-continuum".</summary>
    public string Description => $"{Label} · {Route}";

    /// <summary>Each saved identity's routes to a service the app can list, in the user's order.</summary>
    public static IReadOnlyList<HostingAccount> From(IEnumerable<SavedIdentity> identities) =>
    [
        .. identities.SelectMany(identity => identity.Routes
            .Where(route => Services.Contains(route.Service, StringComparer.Ordinal)
                && (!string.IsNullOrWhiteSpace(route.SshHostAlias) || !string.IsNullOrWhiteSpace(route.HttpsUserName)))
            .Select(route => new HostingAccount(identity.Label, route)))
    ];

    /// <summary>
    /// <c>git@github.com-continuum:owner/name.git</c> over the SSH alias, or
    /// <c>https://continuum915@github.com/owner/name.git</c> over HTTPS (the user picks the stored login).
    /// </summary>
    public string CloneUrl(HostedRepository repository) =>
        UsesSsh
            ? $"git@{Route.SshHostAlias!.Trim()}:{repository.Owner}/{repository.Name}.git"
            : $"https://{Uri.EscapeDataString(Route.HttpsUserName!.Trim())}@{GitHubHost}/{repository.Owner}/{repository.Name}.git";
}
