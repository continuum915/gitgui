namespace GitGui.Domain.Identity;

/// <summary>An <c>~/.ssh/config</c> alias with a key file, and the host <c>ssh -G</c> says it connects to.</summary>
public sealed record DetectedHost(string Alias, string HostName, IReadOnlyList<string> IdentityFiles);

/// <summary>
/// The identities the app offers when the saved list is empty: one per
/// <c>~/.ssh/config</c> alias with a key file, paired with an author email the recent repositories already use. An
/// alias pairs with the author of a repository whose remote uses it, else with an author whose name or email names the
/// alias or key (github.com-hubot, id_ed25519_hubot). Suggestions with the same email become one, which
/// also takes the HTTPS user names those repositories' remotes carry. The user confirms each; nothing is saved here.
/// </summary>
public static class IdentityDetection
{
    // Parts of alias and key names that say nothing about whose key it is.
    private static readonly string[] Generic = ["rsa", "dsa", "ecdsa", "ed25519", "sk", "id", "key", "ssh", "git", "github", "gitlab", "bitbucket", "azure", "com"];

    public static IReadOnlyList<SavedIdentity> Suggest(IReadOnlyList<DetectedHost> hosts, IReadOnlyList<RepositoryIdentity> repositories)
    {
        var suggestions = new List<SavedIdentity>();
        foreach (var host in hosts.Where(host => host.IdentityFiles.Count > 0))
        {
            var author = AuthorFor(host, repositories);
            var route = new IdentityRoute(HostingServices.NameOrHost(host.HostName), host.Alias, null);
            var label = author?.Name?.Value ?? Tokens(host).FirstOrDefault() ?? host.Alias;
            Merge(suggestions, new SavedIdentity(label, author?.Name?.Value ?? "", author?.Email?.Value ?? "", [route]));
        }

        return [.. suggestions.Select(suggestion => WithHttps(suggestion, repositories))];
    }

    private static GitAuthor? AuthorFor(DetectedHost host, IReadOnlyList<RepositoryIdentity> repositories)
    {
        var authors = repositories.Where(repository => repository.Author.Email is not null).ToArray();
        var user = authors.FirstOrDefault(repository => repository.Remotes.Any(remote =>
            remote.Url.Transport == RemoteTransport.Ssh && string.Equals(remote.Url.Host, host.Alias, StringComparison.OrdinalIgnoreCase)));
        return user?.Author ?? authors.Select(repository => repository.Author).FirstOrDefault(author => Tokens(host).Any(token => Names(author, token)));
    }

    /// <summary>"hubot" from the alias github.com-hubot and from the key id_ed25519_hubot.</summary>
    public static IEnumerable<string> Tokens(DetectedHost host) =>
        host.IdentityFiles.Select(file => file.Replace('\\', '/').Split('/')[^1])
            .Prepend(host.Alias)
            .SelectMany(name => name.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries))
            .Where(part => part.Length >= 3 && !Generic.Contains(part, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static bool Names(GitAuthor author, string token) =>
        string.Equals(author.Name?.Value, token, StringComparison.OrdinalIgnoreCase)
        || (author.Email?.Value.Split('@')[0] ?? "").Contains(token, StringComparison.OrdinalIgnoreCase);

    private static void Merge(List<SavedIdentity> suggestions, SavedIdentity suggestion)
    {
        var same = suggestion.AuthorEmail.Length == 0
            ? -1
            : suggestions.FindIndex(item => item.AuthorEmail.Equals(suggestion.AuthorEmail, StringComparison.OrdinalIgnoreCase));
        if (same < 0)
        {
            suggestions.Add(suggestion);
            return;
        }

        suggestions[same] = suggestions[same] with { Routes = [.. suggestions[same].Routes, .. suggestion.Routes] };
    }

    private static SavedIdentity WithHttps(SavedIdentity suggestion, IReadOnlyList<RepositoryIdentity> repositories)
    {
        var routes = repositories
            .Where(repository => suggestion.AuthorEmail.Length > 0 && string.Equals(repository.Author.Email?.Value, suggestion.AuthorEmail, StringComparison.OrdinalIgnoreCase))
            .SelectMany(repository => repository.Remotes)
            .Where(remote => remote.Url.Transport == RemoteTransport.Https && remote.Url.Host is not null && remote.Url.User is { Length: > 0 } user && user != RemoteUrls.Masked)
            .Select(remote => new IdentityRoute(HostingServices.NameOrHost(remote.Url.Host!), null, remote.Url.User))
            .Distinct();
        return suggestion with { Routes = [.. suggestion.Routes, .. routes] };
    }
}
