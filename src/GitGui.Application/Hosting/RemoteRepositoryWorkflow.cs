using GitGui.Application.Abstractions;
using GitGui.Application.Identity;
using GitGui.Domain.Git;
using GitGui.Domain.Hosting;
using GitGui.Domain.Identity;

namespace GitGui.Application.Hosting;

/// <summary>An account's repositories, each with the URL that clones it the account's way, or why they could not be listed.</summary>
public sealed record RemoteRepositoryList(string? Login, IReadOnlyList<RemoteRepository> Repositories, string? Problem = null)
{
    public static RemoteRepositoryList Failed(string problem) => new(null, [], problem);
}

/// <summary>A listed repository and the clone URL that follows the account's route.</summary>
public sealed record RemoteRepository(HostedRepository Repository, string CloneUrl);

/// <summary>Remote repositories for the Clone dialog (network, only on request).</summary>
public interface IRemoteRepositoryWorkflow
{
    /// <summary>The saved identities' routes to services the app can list.</summary>
    IReadOnlyList<HostingAccount> Accounts { get; }

    /// <summary>
    /// Accounts the Identities page's detection suggests (<c>~/.ssh/config</c> aliases with keys, paired with the recent
    /// repositories' authors), for when none is saved. Reads only; nothing is saved.
    /// </summary>
    Task<IReadOnlyList<HostingAccount>> DetectAccountsAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves a detected account's identity (with all its routes). Returns why it was not saved, or null.</summary>
    Task<string?> SaveAsync(HostingAccount account, CancellationToken cancellationToken = default);

    /// <summary>The repositories the account owns. Problems come back on the list; cancellation throws.</summary>
    Task<RemoteRepositoryList> ListAsync(HostingAccount account, CancellationToken cancellationToken = default);
}

/// <summary>
/// Lists an account's repositories with the sign-in Git already has: the account's GitHub login (its HTTPS user name, or
/// the name GitHub greets its SSH key with), then that login's token from the credential helper, then the API.
/// </summary>
public sealed class RemoteRepositoryWorkflow : IRemoteRepositoryWorkflow
{
    private readonly ISavedIdentitiesWorkflow _identities;
    private readonly IGitIdentityService _git;
    private readonly IGitInstallationService _installation;
    private readonly IHostingCredentialStore _credentials;
    private readonly IHostedRepositoryApi _api;

    public RemoteRepositoryWorkflow(ISavedIdentitiesWorkflow identities, IGitIdentityService git, IGitInstallationService installation, IHostingCredentialStore credentials, IHostedRepositoryApi api)
    {
        _identities = identities;
        _git = git;
        _installation = installation;
        _credentials = credentials;
        _api = api;
    }

    public IReadOnlyList<HostingAccount> Accounts => HostingAccount.From(_identities.Identities);

    public async Task<IReadOnlyList<HostingAccount>> DetectAccountsAsync(CancellationToken cancellationToken = default) =>
        HostingAccount.From(await _identities.DetectAsync(cancellationToken), detected: true);

    public async Task<string?> SaveAsync(HostingAccount account, CancellationToken cancellationToken = default) =>
        (await _identities.SaveAsync(null, account.Identity, cancellationToken)).Warning;

    public async Task<RemoteRepositoryList> ListAsync(HostingAccount account, CancellationToken cancellationToken = default)
    {
        var executable = await _installation.ResolveAsync(new GitInstallationRequest(), cancellationToken);
        var (login, problem) = account.UsesSsh ? await SshLoginAsync(account.Route.SshHostAlias!.Trim(), executable, cancellationToken) : (account.Route.HttpsUserName!.Trim(), null);
        if (login is null)
        {
            return RemoteRepositoryList.Failed(problem!);
        }

        var credential = await _credentials.FillAsync(HostingAccount.GitHubHost, login, executable, cancellationToken);
        if (credential is null)
        {
            return RemoteRepositoryList.Failed($"Git's credential helper gave no GitHub sign-in for {login}. Listing repositories needs one, even when you clone over SSH.");
        }

        var listing = await _api.ListOwnedAsync(credential, cancellationToken);
        if (listing.Refused)
        {
            await _credentials.RejectAsync(credential, executable, cancellationToken);
            return RemoteRepositoryList.Failed($"GitHub refused the stored sign-in for {login}. Try again to sign in afresh.");
        }

        if (listing.Problem is not null)
        {
            return RemoteRepositoryList.Failed(listing.Problem);
        }

        await _credentials.ApproveAsync(credential, executable, cancellationToken);
        if (!string.Equals(listing.Login, login, StringComparison.OrdinalIgnoreCase))
        {
            return RemoteRepositoryList.Failed($"The stored GitHub sign-in is for {listing.Login}, not {login}. Sign in as {login} in Git Credential Manager to list its repositories.");
        }

        return new RemoteRepositoryList(listing.Login, [.. listing.Repositories.Select(repository => new RemoteRepository(repository, account.CloneUrl(repository)))]);
    }

    // GitHub names the account an SSH key belongs to ("Hi continuum915!"). The check runs in the user's home folder,
    // since there is no repository yet.
    private async Task<(string? Login, string? Problem)> SshLoginAsync(string alias, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var lookup = await _git.ResolveHostAsync(alias, null, executable, cancellationToken);
        if (lookup.Resolution is null)
        {
            return (null, $"ssh could not resolve the host alias {alias}: {lookup.Problem ?? "no reason given"}");
        }

        var remote = new RemoteIdentity("origin", RemoteUrls.Parse($"git@{alias}:account/check.git"), lookup.Resolution, null, null);
        var check = await _git.CheckAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), remote, executable, cancellationToken);
        return check is { Accepted: true, Account: { Length: > 0 } account } && !account.Contains('/')
            ? (account, null)
            : (null, check.Accepted ? $"GitHub accepted the key for {alias} but did not name an account (a deploy key?)." : check.Message);
    }
}
