namespace GitGui.Domain.Identity;

/// <summary>One author setting the switch writes to this repository's config: <c>user.name</c> or <c>user.email</c>.</summary>
/// <param name="From">The value now, with where it comes from ("octocat, from global config"); null when unset.</param>
public sealed record AuthorChange(string Key, string? From, string To);

/// <summary>
/// What the switch does to one remote: its new URL, or why it stays as it is (<see cref="To"/> null and a
/// <see cref="Reason"/>: another service, already set, a URL with a token in it).
/// </summary>
public sealed record RemoteChange(string Remote, string From, string? To, string? Reason)
{
    public bool IsChanged => To is not null;
}

/// <summary>For a repository without a remote: the URL form to use when adding one ("For GitHub, use git@alias:&lt;owner&gt;/&lt;repo&gt;.git").</summary>
public sealed record UrlForm(string Service, string Url);

/// <summary>
/// Everything switching a repository to a saved identity writes, all in the repository's own config:
/// the author, then each remote on a service the identity reaches, rewritten to its SSH host
/// alias or HTTPS user name. Remotes on other services are listed as unchanged. Nothing global is ever written.
/// </summary>
public sealed record IdentitySwitchPlan(SavedIdentity Identity, IReadOnlyList<AuthorChange> Author, IReadOnlyList<RemoteChange> Remotes)
{
    public bool HasChanges => Author.Count > 0 || Remotes.Any(remote => remote.IsChanged);

    /// <summary>The exact commands, in order.</summary>
    public IReadOnlyList<string> Commands =>
    [
        .. Author.Select(change => $"git config --local {change.Key} {Quote(change.To)}"),
        .. Remotes.Where(remote => remote.IsChanged).Select(remote => $"git remote set-url {remote.Remote} {remote.To}"),
    ];

    /// <summary>The URL forms for a remote added later, one per connection of the identity.</summary>
    public IReadOnlyList<UrlForm> UrlForms => [.. Identity.Routes.Select(route => new UrlForm(route.Service, FormFor(route)))];

    public static IdentitySwitchPlan For(RepositoryIdentity identity, SavedIdentity saved)
    {
        AuthorChange[] author =
        [
            .. Change("user.name", identity.Author.Name, saved.AuthorName),
            .. Change("user.email", identity.Author.Email, saved.AuthorEmail),
        ];
        return new IdentitySwitchPlan(saved, author, [.. identity.Remotes.Select(remote => RemoteFor(remote, saved))]);
    }

    // Written unless this repository's own config already says exactly that.
    private static AuthorChange[] Change(string key, ConfigValue? current, string to) =>
        to.Length == 0 || (current is { Origin.Scope: ConfigScope.Local } && current.Value == to)
            ? []
            : [new AuthorChange(key, current is null ? null : $"{current.Value}, {ScopeText(current.Origin.Scope)}", to)];

    private static RemoteChange RemoteFor(RemoteIdentity remote, SavedIdentity saved)
    {
        var url = remote.Url;
        if (url.Transport is not (RemoteTransport.Ssh or RemoteTransport.Https) || url.Host is null)
        {
            return new RemoteChange(remote.Name, url.Text, null, "No credentials to choose: not an SSH or HTTPS URL.");
        }

        var service = HostingServices.Of(remote) ?? url.Host;
        var ssh = url.Transport == RemoteTransport.Ssh;
        var route = RouteFor(saved, service, ssh);
        if (route is null)
        {
            return new RemoteChange(remote.Name, url.Text, null, $"{saved.Label} has no {(ssh ? "SSH" : "HTTPS")} connection for {service}.");
        }

        if (url.User == RemoteUrls.Masked)
        {
            return new RemoteChange(remote.Name, url.Text, null, "The URL carries an access token; change it in a terminal.");
        }

        var to = ssh ? RemoteUrls.WithHostAlias(url, route.SshHostAlias!) : RemoteUrls.WithUserName(url, route.HttpsUserName!);
        return to == url.Text ? new RemoteChange(remote.Name, url.Text, null, $"Already uses {route.SshHostAlias ?? route.HttpsUserName}.") : new RemoteChange(remote.Name, url.Text, to, null);
    }

    // The identity's connection to this service over the remote's own transport.
    private static IdentityRoute? RouteFor(SavedIdentity saved, string service, bool ssh) =>
        saved.Routes.FirstOrDefault(item => item.Service.Equals(service, StringComparison.OrdinalIgnoreCase)
            && (ssh ? item.SshHostAlias is { Length: > 0 } : item.HttpsUserName is { Length: > 0 }));

    private static string FormFor(IdentityRoute route)
    {
        if (route.SshHostAlias is { Length: > 0 } alias)
        {
            return route.Service == "Azure DevOps" ? $"git@{alias}:v3/<organization>/<project>/<repo>" : $"git@{alias}:<owner>/<repo>.git";
        }

        var user = Uri.EscapeDataString(route.HttpsUserName ?? "");
        return route.Service switch
        {
            "Azure DevOps" => $"https://{user}@dev.azure.com/<organization>/<project>/_git/<repo>",
            "GitHub" => $"https://{user}@github.com/<owner>/<repo>.git",
            "GitLab" => $"https://{user}@gitlab.com/<owner>/<repo>.git",
            "Bitbucket" => $"https://{user}@bitbucket.org/<owner>/<repo>.git",
            var host => $"https://{user}@{host}/<owner>/<repo>.git",
        };
    }

    private static string ScopeText(ConfigScope scope) => scope switch
    {
        ConfigScope.Local => "this repository",
        ConfigScope.Global => "global config",
        ConfigScope.System => "system config",
        _ => "other config",
    };

    // Shown in the command list; quoted when it has spaces, as a shell would need.
    private static string Quote(string value) => value.Any(char.IsWhiteSpace) || value.Length == 0 ? $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\"" : value;
}
