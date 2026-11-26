namespace GitGui.Domain.Identity;

/// <summary>Takes remote URLs apart the way Git reads them.</summary>
public static class RemoteUrls
{
    /// <summary>Stands in for a user name that is really an access token.</summary>
    public const string Masked = "***";

    // Access tokens Git hosts accept as the user name of an HTTPS URL; a longer name than GitHub allows (39) is treated
    // as one too. Masked so a secret is never shown, logged or matched.
    private static readonly string[] TokenPrefixes = ["ghp_", "gho_", "ghu_", "ghs_", "ghr_", "github_pat_", "glpat-"];

    private const int LongestUserName = 39;

    /// <summary>
    /// Parses a URL from <c>git remote -v</c>: <c>scheme://[user[:password]@]host[:port]/path</c>, scp-style
    /// <c>[user@]host:path</c> (a colon before any slash, and not a Windows drive letter), else a local path.
    /// </summary>
    public static RemoteUrl Parse(string url)
    {
        var text = url.Trim();
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd > 0 && text[..schemeEnd].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.'))
        {
            return WithScheme(text, schemeEnd);
        }

        return ScpStyle(text) ?? new RemoteUrl(text, RemoteTransport.Local, RemoteServer.None, text);
    }

    /// <summary>
    /// The SSH URL with its host replaced by an <c>~/.ssh/config</c> alias, keeping the user, port and path:
    /// <c>git@github.com:o/r.git</c> → <c>git@github.com-work:o/r.git</c>; <c>ssh://git@host:2222/o/r</c> → <c>ssh://git@alias:2222/o/r</c>.
    /// </summary>
    public static string WithHostAlias(RemoteUrl url, string alias) => url.IsScpStyle
        ? $"{UserPart(url.User)}{alias}:{url.Path}"
        : $"{SchemeOf(url)}://{UserPart(url.User)}{alias}{PortPart(url.Port)}/{url.Path}";

    /// <summary>The HTTPS URL with <paramref name="user"/> as its user name (escaped), keeping host, port and path; any password is dropped.</summary>
    public static string WithUserName(RemoteUrl url, string user) =>
        $"{SchemeOf(url)}://{Uri.EscapeDataString(user)}@{url.Host}{PortPart(url.Port)}/{url.Path}";

    private static string SchemeOf(RemoteUrl url) => url.Text[..url.Text.IndexOf("://", StringComparison.Ordinal)];

    private static string PortPart(int? port) => port is { } number ? $":{number}" : "";

    private static RemoteUrl WithScheme(string text, int schemeEnd)
    {
        var scheme = text[..schemeEnd];
        var rest = text[(schemeEnd + 3)..];
        var slash = rest.IndexOf('/');
        var authority = slash < 0 ? rest : rest[..slash];
        var path = slash < 0 ? "" : rest[(slash + 1)..];
        var (user, hostPort) = SplitUser(authority);
        var (host, port) = SplitPort(hostPort);
        var shown = $"{scheme}://{UserPart(user)}{hostPort}{(slash < 0 ? "" : rest[slash..])}";
        return new RemoteUrl(shown, TransportOf(scheme.ToLowerInvariant()), new RemoteServer(host.Length == 0 ? null : host, user, port), path);
    }

    private static RemoteUrl? ScpStyle(string text)
    {
        var colon = text.StartsWith('[') ? text.IndexOf("]:", StringComparison.Ordinal) + 1 : text.IndexOf(':');
        var slash = text.IndexOfAny(['/', '\\']);
        var isDrive = colon == 1 && char.IsAsciiLetter(text[0]);
        if (colon <= 0 || (slash >= 0 && slash < colon) || isDrive)
        {
            return null;
        }

        var (user, host) = SplitUser(text[..colon]);
        host = host.Trim('[', ']');
        var path = text[(colon + 1)..].TrimStart('/');
        var shown = $"{UserPart(user)}{text[(text.LastIndexOf('@', colon - 1) + 1)..]}";
        return new RemoteUrl(shown, RemoteTransport.Ssh, new RemoteServer(host, user, null), path) { IsScpStyle = true };
    }

    // "user:password@host" → ("user", "host"); the password is dropped and a token-like user masked.
    private static (string? User, string Remainder) SplitUser(string authority)
    {
        var at = authority.LastIndexOf('@');
        if (at < 0)
        {
            return (null, authority);
        }

        var user = authority[..at].Split(':', 2)[0];
        return (IsToken(user) ? Masked : user, authority[(at + 1)..]);
    }

    private static (string Host, int? Port) SplitPort(string hostPort)
    {
        var close = hostPort.LastIndexOf(']');
        var colon = hostPort.LastIndexOf(':');
        if (colon > close && int.TryParse(hostPort[(colon + 1)..], out var port))
        {
            return (hostPort[..colon].Trim('[', ']'), port);
        }

        return (hostPort.Trim('[', ']'), null);
    }

    private static string UserPart(string? user) => user is null ? "" : user + "@";

    private static bool IsToken(string user) =>
        user.Length > LongestUserName || TokenPrefixes.Any(prefix => user.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static RemoteTransport TransportOf(string scheme) => scheme switch
    {
        "ssh" or "git+ssh" or "ssh+git" => RemoteTransport.Ssh,
        "https" or "http" => RemoteTransport.Https,
        "file" => RemoteTransport.Local,
        _ => RemoteTransport.Other,
    };
}
