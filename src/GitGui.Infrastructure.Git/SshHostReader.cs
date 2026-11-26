using System.ComponentModel;
using System.Globalization;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Asks the ssh Git uses what it makes of a remote's host with <c>ssh -G</c>, which prints the resolved configuration
/// and connects to nothing. Any failure comes back as a reason, never an exception: one unreadable host must not hide
/// the rest of the identity.
/// </summary>
internal sealed class SshHostReader
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    // PuTTY's programs (GIT_SSH=plink.exe) have no -G and do not read OpenSSH's configuration.
    private static readonly string[] PuttyPrograms = ["plink", "tortoiseplink", "putty"];

    private readonly IGitProcessRunner _runner;
    private readonly IdentityEnvironment _environment;

    public SshHostReader(IGitProcessRunner runner, IdentityEnvironment environment)
    {
        _runner = runner;
        _environment = environment;
    }

    public async Task<(SshResolution? Resolution, string? Problem)> ResolveAsync(
        SshProgram ssh, RemoteUrl url, string repositoryPath, CancellationToken cancellationToken)
    {
        if (url.Host is not { Length: > 0 } host || host.StartsWith('-'))
        {
            return (null, "The URL has no host for ssh to look up.");
        }

        if (PuttyPrograms.Contains(Path.GetFileNameWithoutExtension(ssh.Program), StringComparer.OrdinalIgnoreCase))
        {
            return (null, $"Git uses {Path.GetFileName(ssh.Program)} (PuTTY), whose settings the app cannot read.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Limit);
        try
        {
            var result = await _runner.RunWithEnvironmentAsync(ssh.Program, repositoryPath, Arguments(ssh, url, host), _environment.Overrides, timeout.Token);
            var resolution = result.ExitCode == 0 ? SshResolution.Parse(host, result.StandardOutput) : null;
            return resolution is null ? (null, Failure(result)) : (resolution, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, $"ssh did not answer within {Limit.TotalSeconds:0} seconds.");
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            return (null, $"Could not run {ssh.Program}: {exception.Message}");
        }
    }

    // The destination as Git passes it: user@host, and -p for an ssh:// port; the command's own words come first.
    private static List<string> Arguments(SshProgram ssh, RemoteUrl url, string host)
    {
        var arguments = new List<string>(ssh.Arguments) { "-G" };
        if (url.Port is { } port)
        {
            arguments.AddRange(["-p", port.ToString(CultureInfo.InvariantCulture)]);
        }

        arguments.Add(url.User is { } user && user != RemoteUrls.Masked ? $"{user}@{host}" : host);
        return arguments;
    }

    // ssh notes "Pseudo-terminal will not be allocated" on stderr whenever stdin is not a terminal; that is not the error.
    private static string Failure(GitCommandResult result)
    {
        var line = result.StandardError
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(text => !text.StartsWith("Pseudo-terminal", StringComparison.Ordinal));
        return line is null ? $"ssh -G failed (exit code {result.ExitCode})." : $"ssh -G failed: {GitDiagnostics.Sanitize(line)}";
    }
}
