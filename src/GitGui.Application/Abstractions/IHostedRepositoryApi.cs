using GitGui.Domain.Hosting;

namespace GitGui.Application.Abstractions;

/// <summary>
/// What a hosting service's API answered: the account the sign-in belongs to and its repositories, or why not.
/// <see cref="Refused"/> means the service rejected the sign-in itself (an expired or revoked token).
/// </summary>
public sealed record HostedRepositoryListing(string? Login, IReadOnlyList<HostedRepository> Repositories, string? Problem = null, bool Refused = false)
{
    public static HostedRepositoryListing Failed(string problem, bool refused = false) => new(null, [], problem, refused);
}

/// <summary>A hosting service's web API (network). Never throws for an HTTP or network failure; it reports one.</summary>
public interface IHostedRepositoryApi
{
    /// <summary>The repositories the signed-in account owns, most recently updated first.</summary>
    Task<HostedRepositoryListing> ListOwnedAsync(HostingCredential credential, CancellationToken cancellationToken = default);
}
