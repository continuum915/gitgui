using System.Text.RegularExpressions;
using GitGui.Domain.Git;

namespace GitGui.Domain.Identity;

/// <summary>
/// What a remote said when asked on request: whether it
/// accepted the credentials, the account it named (GitHub SSH only), a sentence for the panel, and Git's or ssh's output.
/// </summary>
public sealed record ConnectionCheck(bool Accepted, string? Account, string Message, string? Details = null)
{
    public static ConnectionCheck Failed(string message, string? details = null) => new(false, null, message, details);
}

/// <summary>Reads the output of the two checks: <c>ssh -T</c> against GitHub, and <c>git ls-remote --heads</c> for everything else.</summary>
public static partial class ConnectionChecks
{
    private static readonly string[] Unreachable =
        ["Could not resolve hostname", "Could not resolve host", "Connection timed out", "Connection refused", "Network is unreachable", "Operation timed out", "Failed to connect"];

    private static readonly string[] SignIn =
        ["Authentication failed", "could not read Username", "could not read Password", "terminal prompts disabled", "Permission denied", "Public key authentication failed", "Invalid username or password", "returned error: 403"];

    private static readonly string[] NotFound = ["Repository not found", "does not appear to be a git repository", "returned error: 404", "not found"];

    /// <summary>
    /// GitHub answers an SSH key it accepts with "Hi &lt;login&gt;! You've successfully authenticated, but GitHub does not provide
    /// shell access." and exit code 1 (a deploy key says "Hi &lt;owner&gt;/&lt;repo&gt;!").
    /// </summary>
    public static ConnectionCheck FromGitHubSsh(int exitCode, string output, string host, string? keyFile)
    {
        var details = Details(output);
        if (Greeting().Match(output) is { Success: true } hi)
        {
            var account = hi.Groups["login"].Value;
            return new ConnectionCheck(true, account, $"Authenticated as {account}", details);
        }

        if (output.Contains("Host key verification failed", StringComparison.OrdinalIgnoreCase))
        {
            return ConnectionCheck.Failed($"This computer does not know {host}'s host key yet. Run ssh -T git@{host} once in a terminal to check and accept it.", details);
        }

        if (output.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
        {
            return ConnectionCheck.Failed(keyFile is null ? "The server refused every key ssh offered." : $"The server refused the key {FileName(keyFile)}.", details);
        }

        return Has(output, Unreachable)
            ? ConnectionCheck.Failed($"Could not reach {host}.", details)
            : ConnectionCheck.Failed($"ssh could not connect to {host} (exit code {exitCode}).", details);
    }

    /// <summary><c>git ls-remote --heads</c>: success means the server let this sign-in list the branches.</summary>
    public static ConnectionCheck FromLsRemote(int exitCode, string output, string host)
    {
        var details = Details(output);
        if (exitCode == 0)
        {
            return new ConnectionCheck(true, null, "Connected: the server accepted the sign-in and listed the branches.", details);
        }

        return Has(output, SignIn) ? ConnectionCheck.Failed($"{host} did not accept the sign-in.", details)
            : Has(output, NotFound) ? ConnectionCheck.Failed("The repository was not found, or this account cannot see it.", details)
            : Has(output, Unreachable) ? ConnectionCheck.Failed($"Could not reach {host}.", details)
            : ConnectionCheck.Failed($"Git could not connect to {host}.", details);
    }

    private static bool Has(string output, string[] markers) => markers.Any(marker => output.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static string? Details(string output) => GitDiagnostics.Sanitize(output.Trim()) is { Length: > 0 } text ? text : null;

    private static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    [GeneratedRegex(@"Hi (?<login>[^!\s]+)! You've successfully authenticated")]
    private static partial Regex Greeting();
}
