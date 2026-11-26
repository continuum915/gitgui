using System.Text.RegularExpressions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Turns a failed clone into a plain sentence naming the host; Git's full output stays in the details.</summary>
public static partial class CloneFailure
{
    private static readonly string[] Authentication =
        ["Authentication failed", "could not read Username", "could not read Password", "terminal prompts disabled", "Permission denied (publickey", "Host key verification failed", "Invalid username or password"];

    private static readonly string[] NotFound =
        ["Repository not found", "does not appear to be a git repository", "does not exist", "returned error: 404", "not found"];

    private static readonly string[] Network =
        ["Could not resolve host", "Could not connect", "Connection timed out", "Connection refused", "Failed to connect", "unable to access", "Could not resolve hostname"];

    public static GitCommandException For(string url, GitCommandResult result)
    {
        var text = result.StandardError + "\n" + result.StandardOutput;
        bool Has(string[] markers) => markers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));

        var message = Has(Authentication) ? $"Git could not sign in to {Host(url)}. Sign in with Git Credential Manager or set up an SSH key, then try again."
            : Has(NotFound) ? $"{url} was not found, or you do not have access to it.{Suggestion(url)}"
            : Has(Network) ? $"Could not reach {Host(url)}."
            : $"Git could not clone {url}.";
        return new GitCommandException(message, result);
    }

    /// <summary>For a browser address pasted as the URL: what it is and the clone URL to try.</summary>
    private static string Suggestion(string url) =>
        CloneUrlHints.For(url) is { } hint ? $" {hint.Reason}; try {hint.Suggested}, or copy the URL from Repos > Clone." : string.Empty;

    /// <summary>"github.com" for https://github.com/acme/ledger.git, ssh://… and git@github.com:acme/ledger.git; a local path as it is.</summary>
    public static string Host(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Host.Length > 0)
        {
            return uri.Host;
        }

        var scp = ScpLike().Match(url);
        return scp.Success ? scp.Groups["host"].Value : url;
    }

    // user@host:path, but not C:\path (a drive letter is one character).
    [GeneratedRegex(@"^(?:[^@/\\]+@)?(?<host>[^:/\\]{2,}):")]
    private static partial Regex ScpLike();
}
