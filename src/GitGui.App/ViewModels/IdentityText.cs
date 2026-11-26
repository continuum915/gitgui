using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>How the identity reads are put into words.</summary>
public static class IdentityText
{
    public const string NoAuthor = "No author";

    /// <summary>
    /// The chip: the saved identity's label when the author matches one, otherwise the author's name, then the main
    /// remote's kind: "hubot · GitHub SSH", "octocat · Azure DevOps HTTPS", "octocat · no remote".
    /// </summary>
    public static string Chip(RepositoryIdentity identity, IdentityMatch match) =>
        $"{match.Author?.Label ?? identity.Author.Name?.Value ?? NoAuthor} · {(Primary(identity) is { } remote ? Kind(remote) : "no remote")}";

    public static string ChipTip(RepositoryIdentity identity, IdentityMatch match)
    {
        var author = identity.Author.Email is { } email ? $"Commits as {identity.Author.Name?.Value ?? NoAuthor} <{email.Value}>" : "No author email set";
        var remotes = identity.Remotes.Count switch { 0 => "no remote", 1 => "1 remote", var n => $"{n} remotes" };
        return match.MismatchText is { } mismatch ? $"{mismatch} Click for details." : $"{author} · {remotes}. Click for details.";
    }

    /// <summary>The remote the chip describes: origin when there is one, otherwise the first.</summary>
    public static RemoteIdentity? Primary(RepositoryIdentity identity) =>
        identity.Remotes.FirstOrDefault(remote => remote.Name == "origin") ?? identity.Remotes.FirstOrDefault();

    /// <summary>"GitHub SSH", "Azure DevOps HTTPS", "SSH" for an unknown host, "local folder".</summary>
    public static string Kind(RemoteIdentity remote) => remote.Url.Transport switch
    {
        RemoteTransport.Local => "local folder",
        RemoteTransport.Other => "other",
        var transport => Service(remote) is { } service ? $"{service} {Transport(transport)}" : Transport(transport),
    };

    public static string? Service(RemoteIdentity remote) => HostingServices.Of(remote);

    /// <summary>"from this repository · .git/config", "from global config · C:/Users/me/.gitconfig".</summary>
    public static string Origin(ConfigValue value)
    {
        var scope = value.Origin.Scope switch
        {
            ConfigScope.Local => "this repository",
            ConfigScope.Worktree => "this worktree",
            ConfigScope.Global => "global config",
            ConfigScope.System => "system config",
            ConfigScope.Command => "the command line",
            _ => "config",
        };
        return value.Origin.File.Length == 0 || value.Origin.Scope == ConfigScope.Command ? $"from {scope}" : $"from {scope} · {value.Origin.File}";
    }

    public static string SshSourceText(SshSource source) => source switch
    {
        SshSource.CoreSshCommand => "set by core.sshCommand",
        SshSource.GitSshCommand => "set by GIT_SSH_COMMAND",
        SshSource.GitSsh => "set by GIT_SSH",
        _ => "the ssh that comes with Git",
    };

    private static string Transport(RemoteTransport transport) => transport == RemoteTransport.Ssh ? "SSH" : "HTTPS";
}
