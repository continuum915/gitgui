namespace GitGui.Domain.Identity;

/// <summary>
/// A login a credential helper keeps, by name only: the store's target (Git Credential Manager on Windows uses
/// <c>git:https://[user@]host[/path]</c>) and the account's user name. Never the secret.
/// </summary>
public sealed record StoredLogin(string Target, string UserName);

/// <summary>Which stored logins Git would use for an HTTPS remote.</summary>
public static class StoredLogins
{
    private const string TargetPrefix = "git:";

    /// <summary>
    /// The user names of the logins for <paramref name="url"/>, most specific first: the same host and port; a target with
    /// a user only for a URL with that user (and a URL with a user only takes logins in that name); a target path only
    /// with <c>credential.useHttpPath</c>, and then only one the URL's path starts with (Git Credential Manager keeps
    /// Azure DevOps logins per organisation). Azure DevOps puts the organisation, not an account, in the URL's user
    /// (<c>https://octocat@dev.azure.com/octocat/…</c>), so there the URL's user is not compared.
    /// </summary>
    public static IReadOnlyList<string> Matching(IEnumerable<StoredLogin> logins, RemoteUrl url, bool useHttpPath)
    {
        if (url.Transport != RemoteTransport.Https || url.Host is null)
        {
            return [];
        }

        return logins
            .Select(login => (Login: login, Target: TargetOf(login)))
            .Where(pair => pair.Target is not null && Matches(pair.Target, pair.Login.UserName, url, useHttpPath))
            .OrderByDescending(pair => pair.Target!.User is not null)
            .ThenByDescending(pair => pair.Target!.Path.Length)
            .Select(pair => pair.Login.UserName)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static RemoteUrl? TargetOf(StoredLogin login) =>
        login.Target.StartsWith(TargetPrefix, StringComparison.OrdinalIgnoreCase)
            ? RemoteUrls.Parse(login.Target[TargetPrefix.Length..]) is { Transport: RemoteTransport.Https } target ? target : null
            : null;

    private static bool Matches(RemoteUrl target, string userName, RemoteUrl url, bool useHttpPath)
    {
        var sameHost = string.Equals(target.Host, url.Host, StringComparison.OrdinalIgnoreCase) && target.Port == url.Port;
        var user = target.User ?? userName;
        var sameUser = url.User is null || IsAzureDevOps(url.Host!)
            ? target.User is null
            : string.Equals(user, url.User, StringComparison.OrdinalIgnoreCase);
        return sameHost && sameUser && PathMatches(target.Path.TrimEnd('/'), url.Path, useHttpPath);
    }

    private static bool IsAzureDevOps(string host) =>
        host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase);

    private static bool PathMatches(string targetPath, string urlPath, bool useHttpPath) =>
        targetPath.Length == 0
        || (useHttpPath && (string.Equals(urlPath, targetPath, StringComparison.OrdinalIgnoreCase)
            || urlPath.StartsWith(targetPath + "/", StringComparison.OrdinalIgnoreCase)));
}
