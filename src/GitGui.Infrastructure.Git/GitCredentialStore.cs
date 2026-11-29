using System.Text;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// <c>git credential fill | approve | reject</c>, which hand the request to the configured credential helper (Git
/// Credential Manager on Windows, which may show its own sign-in window). The secret travels on stdin and stdout only:
/// it is never put on a command line, in an exception, or in the log.
/// </summary>
public sealed class GitCredentialStore : IHostingCredentialStore
{
    private readonly IGitProcessRunner _runner;

    public GitCredentialStore(IGitProcessRunner runner)
    {
        _runner = runner;
    }

    public async Task<HostingCredential?> FillAsync(string host, string? userName, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync("fill", Request(host, userName, null), executable, cancellationToken);
        if (result.ExitCode != 0)
        {
            return null;
        }

        var fields = Parse(Encoding.UTF8.GetString(result.Output));
        return fields.TryGetValue("password", out var secret) && secret.Length > 0
            ? new HostingCredential(host, fields.GetValueOrDefault("username") ?? userName ?? string.Empty, secret)
            : null;
    }

    public Task ApproveAsync(HostingCredential credential, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        RunAsync("approve", Request(credential.Host, credential.UserName, credential.Secret), executable, cancellationToken);

    public Task RejectAsync(HostingCredential credential, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        RunAsync("reject", Request(credential.Host, credential.UserName, credential.Secret), executable, cancellationToken);

    /// <summary>The <c>key=value</c> lines Git's credential protocol answers with.</summary>
    public static IReadOnlyDictionary<string, string> Parse(string output)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            var equals = text.IndexOf('=');
            if (equals > 0)
            {
                fields[text[..equals]] = text[(equals + 1)..];
            }
        }

        return fields;
    }

    // One attribute per line, ending with a blank line. A value with a line break would start a new attribute.
    private static byte[] Request(string host, string? userName, string? secret)
    {
        var lines = new StringBuilder("protocol=https\n").Append("host=").Append(Clean(host)).Append('\n');
        if (!string.IsNullOrEmpty(userName))
        {
            lines.Append("username=").Append(Clean(userName)).Append('\n');
        }

        if (secret is not null)
        {
            lines.Append("password=").Append(Clean(secret)).Append('\n');
        }

        return Encoding.UTF8.GetBytes(lines.Append('\n').ToString());
    }

    private static string Clean(string value) =>
        value.Contains('\n') || value.Contains('\r') || value.Contains('\0')
            ? throw new ArgumentException("A credential value cannot contain a line break.", nameof(value))
            : value;

    private Task<GitBytesResult> RunAsync(string action, byte[] input, GitExecutableInfo executable, CancellationToken cancellationToken) =>
        _runner.RunBytesAsync(executable.ExecutablePath, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ["credential", action], input, cancellationToken);
}
