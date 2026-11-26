using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Application.Abstractions;

/// <summary>Reads who a repository commits and pushes as. No network, no secrets.</summary>
public interface IGitIdentityService
{
    /// <summary>
    /// The author with its scopes, and each remote's push URL with what its SSH host resolves to or which stored HTTPS
    /// logins match. A failure to resolve one SSH host is reported on that remote and never fails the read.
    /// </summary>
    Task<RepositoryIdentity> ReadAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the ssh Git uses makes of a host alias (<c>ssh -G</c>, no network), with Git's choice of ssh as configured for
    /// <paramref name="repositoryPath"/>, or globally when it is null. Problems come back on the lookup, never as exceptions.
    /// </summary>
    Task<SshHostLookup> ResolveHostAsync(string alias, string? repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a switch to the repository's own config, in the plan's order: <c>git config --local</c> for the author, then
    /// <c>git remote set-url</c>. A remote that no longer exists is a refusal (<see cref="GitCommandException.IsRefusal"/>).
    /// </summary>
    Task ApplyAsync(string repositoryPath, IdentitySwitchPlan plan, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks the remote whether it accepts this computer's credentials (network; only on request): GitHub SSH names the
    /// account. Failures come back as a check that was not accepted; cancellation surfaces as OperationCanceledException.
    /// </summary>
    Task<ConnectionCheck> CheckAsync(string repositoryPath, RemoteIdentity remote, GitExecutableInfo executable, CancellationToken cancellationToken = default);
}
