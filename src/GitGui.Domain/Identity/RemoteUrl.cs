namespace GitGui.Domain.Identity;

/// <summary>How Git reaches a remote, which decides where its push credentials come from.</summary>
public enum RemoteTransport
{
    /// <summary>scp-style (<c>git@host:owner/repo.git</c>) or <c>ssh://</c>: the host is looked up in the ssh config.</summary>
    Ssh,

    /// <summary><c>https://</c> or <c>http://</c>: the credential helper supplies a stored login.</summary>
    Https,

    /// <summary>A path or <c>file://</c> URL: no credentials.</summary>
    Local,

    /// <summary>Any other scheme (<c>git://</c>, a remote helper): the app cannot tell.</summary>
    Other,
}

/// <summary>
/// A remote URL taken apart. <see cref="Text"/> is safe to show: a password is removed and a user name that is really
/// an access token is masked (<see cref="RemoteUrls.Parse"/>). <see cref="Path"/> has no leading slash.
/// </summary>
public sealed record RemoteUrl(string Text, RemoteTransport Transport, RemoteServer Server, string Path)
{
    public bool IsScpStyle { get; init; }

    public string? Host => Server.Host;

    public string? User => Server.User;

    public int? Port => Server.Port;
}

/// <summary>The server part of a remote URL; all null for a local path.</summary>
public sealed record RemoteServer(string? Host, string? User, int? Port)
{
    public static RemoteServer None { get; } = new(null, null, null);
}
