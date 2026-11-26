using System.ComponentModel;
using System.Globalization;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// The on-request network check. GitHub over SSH: <c>ssh -T</c>
/// with the ssh Git uses, in batch mode (never a prompt), which names the account. Everything else: <c>git ls-remote
/// --heads</c>, which only says whether the sign-in works; a credential helper may show its own sign-in window.
/// </summary>
internal sealed class ConnectionChecker
{
    private readonly IGitProcessRunner _runner;
    private readonly IdentityEnvironment _environment;
    private readonly SshProgramResolver _ssh;

    public ConnectionChecker(IGitProcessRunner runner, IdentityEnvironment environment, SshProgramResolver ssh)
    {
        _runner = runner;
        _environment = environment;
        _ssh = ssh;
    }

    public async Task<ConnectionCheck> CheckAsync(string repositoryPath, RemoteIdentity remote, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var host = remote.Url.Host ?? remote.Name;
        if (remote.Url.Transport == RemoteTransport.Ssh && HostingServices.Of(remote) == "GitHub")
        {
            var ssh = await _ssh.ResolveAsync(repositoryPath, executable, cancellationToken);
            try
            {
                var result = await _runner.RunWithEnvironmentAsync(ssh.Program, repositoryPath, Arguments(ssh, remote.Url, host), _environment.Overrides, cancellationToken);
                return ConnectionChecks.FromGitHubSsh(result.ExitCode, result.StandardError + "\n" + result.StandardOutput, host, remote.Ssh?.IdentityFiles.FirstOrDefault());
            }
            catch (Exception exception) when (exception is Win32Exception or IOException)
            {
                return ConnectionCheck.Failed($"Could not run {ssh.Program}: {exception.Message}");
            }
        }

        var listed = await _runner.RunWithEnvironmentAsync(
            executable.ExecutablePath, repositoryPath, ["ls-remote", "--heads", remote.Name], _environment.Overrides, cancellationToken);
        return ConnectionChecks.FromLsRemote(listed.ExitCode, listed.StandardError + "\n" + listed.StandardOutput, host);
    }

    // As Git would connect: the command's own words, then batch mode (a passphrase or host key prompt fails instead of waiting).
    private static List<string> Arguments(SshProgram ssh, RemoteUrl url, string host)
    {
        var arguments = new List<string>(ssh.Arguments) { "-T", "-o", "BatchMode=yes", "-o", "ConnectTimeout=20" };
        if (url.Port is { } port)
        {
            arguments.AddRange(["-p", port.ToString(CultureInfo.InvariantCulture)]);
        }

        arguments.Add($"{(url.User is { Length: > 0 } user && user != RemoteUrls.Masked ? user : "git")}@{host}");
        return arguments;
    }
}
