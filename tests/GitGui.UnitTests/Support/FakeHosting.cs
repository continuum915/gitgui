using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.Domain.Hosting;

namespace GitGui.UnitTests.Support;

/// <summary>Git's credential helper for tests: one token per user name; records approvals and rejections. No real secrets.</summary>
internal sealed class FakeCredentials : IHostingCredentialStore
{
    /// <summary>Tokens the helper hands out, by user name; a user without one gets no sign-in.</summary>
    public Dictionary<string, string> Tokens { get; } = new(StringComparer.OrdinalIgnoreCase) { ["continuum915"] = "token-continuum" };

    public List<(string Host, string? User)> Filled { get; } = [];

    public List<HostingCredential> Approved { get; } = [];

    public List<HostingCredential> Rejected { get; } = [];

    public Task<HostingCredential?> FillAsync(string host, string? userName, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        Filled.Add((host, userName));
        return Task.FromResult(userName is not null && Tokens.TryGetValue(userName, out var token) ? new HostingCredential(host, userName, token) : null);
    }

    public Task ApproveAsync(HostingCredential credential, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        Approved.Add(credential);
        return Task.CompletedTask;
    }

    public Task RejectAsync(HostingCredential credential, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        Rejected.Add(credential);
        return Task.CompletedTask;
    }
}

/// <summary>A hosting API for tests: answers by token; a hook can hold a request to test loading and cancellation.</summary>
internal sealed class FakeHostingApi : IHostedRepositoryApi
{
    public static HostedRepository Repo(string owner, string name, string? description = null, bool isPrivate = false, bool fork = false, bool archived = false) =>
        new(owner, name)
        {
            Description = description,
            IsPrivate = isPrivate,
            IsFork = fork,
            IsArchived = archived,
            UpdatedAt = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero),
        };

    /// <summary>What each token lists; a token without an entry is refused.</summary>
    public Dictionary<string, HostedRepositoryListing> Listings { get; } = new(StringComparer.Ordinal)
    {
        ["token-continuum"] = new("continuum915",
        [
            Repo("continuum915", "gitapp-public", "A graphical Git client for Windows"),
            Repo("continuum915", "ledger", "Double-entry bookkeeping", isPrivate: true),
            Repo("continuum915", "dotfiles", fork: true),
            Repo("continuum915", "old-site", archived: true),
        ]),
    };

    public Func<CancellationToken, Task>? Hook { get; set; }

    public List<string> Tokens { get; } = [];

    public async Task<HostedRepositoryListing> ListOwnedAsync(HostingCredential credential, CancellationToken cancellationToken = default)
    {
        Tokens.Add(credential.Secret);
        if (Hook is not null)
        {
            await Hook(cancellationToken);
        }

        return Listings.TryGetValue(credential.Secret, out var listing) ? listing : HostedRepositoryListing.Failed("GitHub refused the sign-in.", refused: true);
    }
}
