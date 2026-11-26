namespace GitGui.Domain.Identity;

/// <summary>A remote and the saved identity its push credentials belong to.</summary>
public sealed record RemoteMatch(RemoteIdentity Remote, SavedIdentity Identity);

/// <summary>
/// Which saved identity each half of a repository's identity belongs to.
/// <see cref="Author"/> matches by email; a remote matches by its SSH host alias, or for HTTPS by its service and the
/// user name in the URL or a stored login. Halves that match nothing are unknown, and unknown halves never mismatch.
/// </summary>
public sealed record IdentityMatch(SavedIdentity? Author, IReadOnlyList<RemoteMatch> Remotes)
{
    public static IdentityMatch None { get; } = new(null, []);

    /// <summary>The first remote (origin first) whose identity is not the author's, when both are known.</summary>
    public RemoteMatch? Mismatch => Author is null
        ? null
        : Remotes.OrderBy(match => match.Remote.Name == "origin" ? 0 : 1)
            .FirstOrDefault(match => !Same(match.Identity, Author));

    /// <summary>"Commits are authored as hubot, but origin pushes with the key for octocat."</summary>
    public string? MismatchText => Mismatch is { } mismatch
        ? $"Commits are authored as {Author!.Label}, but {mismatch.Remote.Name} pushes with the {(mismatch.Remote.Url.Transport == RemoteTransport.Ssh ? "key" : "login")} for {mismatch.Identity.Label}."
        : null;

    /// <summary>
    /// After a connection check named an account: "origin accepted the key as octocat, but this repository commits as
    /// hubot." Null when the author matches no saved identity or the account is that identity's.
    /// </summary>
    public string? CheckMismatchText(RemoteIdentity remote, ConnectionCheck check) =>
        check.Account is { } account && Author is { } author && !Equal(account, author.Label) && !Equal(account, author.AuthorName)
            ? $"{remote.Name} accepted the {(remote.Url.Transport == RemoteTransport.Ssh ? "key" : "login")} as {account}, but this repository commits as {author.Label}."
            : null;

    /// <summary>The saved identity the remote's credentials belong to, if any.</summary>
    public SavedIdentity? For(RemoteIdentity remote) => Remotes.FirstOrDefault(match => match.Remote == remote)?.Identity;

    public static IdentityMatch For(RepositoryIdentity identity, IReadOnlyList<SavedIdentity> saved)
    {
        if (saved.Count == 0)
        {
            return None;
        }

        var email = identity.Author.Email?.Value;
        var author = email is null ? null : saved.FirstOrDefault(item => Equal(item.AuthorEmail, email));
        var remotes = identity.Remotes
            .Select(remote => (Remote: remote, Identity: saved.FirstOrDefault(item => item.Routes.Any(route => Reaches(route, remote)))))
            .Where(pair => pair.Identity is not null)
            .Select(pair => new RemoteMatch(pair.Remote, pair.Identity!))
            .ToArray();
        return new IdentityMatch(author, remotes);
    }

    /// <summary>The route is how this remote signs in: the same SSH host alias, or the same service and HTTPS user.</summary>
    public static bool Reaches(IdentityRoute route, RemoteIdentity remote) => remote.Url.Transport switch
    {
        RemoteTransport.Ssh => route.SshHostAlias is { Length: > 0 } alias && Equal(alias, remote.Url.Host),
        RemoteTransport.Https => route.HttpsUserName is { Length: > 0 } user
            && remote.Url.Host is { } host && Equal(route.Service, HostingServices.NameOrHost(host))
            && (Equal(user, remote.Url.User) || (remote.Https?.StoredUserNames ?? []).Any(name => Equal(user, name))),
        _ => false,
    };

    private static bool Same(SavedIdentity left, SavedIdentity right) => Equal(left.Label, right.Label);

    private static bool Equal(string? left, string? right) => string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
}
