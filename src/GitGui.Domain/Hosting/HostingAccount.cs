using GitGui.Domain.Identity;

namespace GitGui.Domain.Hosting;

/// <summary>
/// An identity's way into a hosting service whose repositories the app can list. A repository chosen through it is
/// cloned the same way: over the identity's SSH host alias (which picks its key), or over HTTPS as its user. The identity
/// is a saved one, or one detection suggests (<see cref="IsDetected"/>) that the user has not saved yet.
/// </summary>
public sealed record HostingAccount(SavedIdentity Identity, IdentityRoute Route)
{
    /// <summary>The services the app can list repositories for.</summary>
    public static IReadOnlyList<string> Services { get; } = ["GitHub"];

    /// <summary>The host Git and the credential helper use for the service's HTTPS URLs.</summary>
    public const string GitHubHost = "github.com";

    /// <summary>Suggested from <c>~/.ssh/config</c> and the recent repositories, not saved.</summary>
    public bool IsDetected { get; init; }

    public string Label => Identity.Label;

    public bool UsesSsh => !string.IsNullOrWhiteSpace(Route.SshHostAlias);

    /// <summary>"continuum · GitHub via github.com-continuum"; "continuum (detected) · …" for one not saved, early enough to stay in view.</summary>
    public string Description => IsDetected ? $"{Label} (detected) · {Route}" : $"{Label} · {Route}";

    /// <summary>Each identity's routes to a service the app can list, in the given order.</summary>
    public static IReadOnlyList<HostingAccount> From(IEnumerable<SavedIdentity> identities, bool detected = false) =>
    [
        .. identities.SelectMany(identity => identity.Routes
            .Where(route => Services.Contains(route.Service, StringComparer.Ordinal)
                && (!string.IsNullOrWhiteSpace(route.SshHostAlias) || !string.IsNullOrWhiteSpace(route.HttpsUserName)))
            .Select(route => new HostingAccount(identity, route) { IsDetected = detected }))
    ];

    /// <summary>The same route, so a selection survives the list being rebuilt (after saving, say).</summary>
    public bool SameRoute(HostingAccount other) => Route == other.Route;

    /// <summary>
    /// <c>git@github.com-continuum:owner/name.git</c> over the SSH alias, or
    /// <c>https://continuum915@github.com/owner/name.git</c> over HTTPS (the user picks the stored login).
    /// </summary>
    public string CloneUrl(HostedRepository repository) =>
        UsesSsh
            ? $"git@{Route.SshHostAlias!.Trim()}:{repository.Owner}/{repository.Name}.git"
            : $"https://{Uri.EscapeDataString(Route.HttpsUserName!.Trim())}@{GitHubHost}/{repository.Owner}/{repository.Name}.git";
}
