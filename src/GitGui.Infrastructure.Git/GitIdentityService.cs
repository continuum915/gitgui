using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Reads a repository's identity: the author with its scopes, and each remote's
/// push URL with what its SSH host resolves to or which stored HTTPS logins match. Never touches the network, never
/// opens a key file and never asks a credential helper for a login (<c>git credential fill</c> returns the secret).
/// </summary>
public sealed class GitIdentityService : IGitIdentityService
{
    private readonly IGitProcessRunner _runner;
    private readonly IStoredLoginReader _logins;
    private readonly IdentityEnvironment _environment;
    private readonly SshProgramResolver _ssh;
    private readonly SshHostReader _hosts;
    private readonly ConnectionChecker _checker;

    public GitIdentityService(IGitProcessRunner runner, IStoredLoginReader logins, IdentityEnvironment? environment = null)
    {
        _runner = runner;
        _logins = logins;
        _environment = environment ?? IdentityEnvironment.Inherited;
        _ssh = new SshProgramResolver(runner, _environment);
        _hosts = new SshHostReader(runner, _environment);
        _checker = new ConnectionChecker(runner, _environment, _ssh);
    }

    public async Task<RepositoryIdentity> ReadAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var git = new Reader(this, repositoryPath, executable, cancellationToken);
        var author = new GitAuthor(await git.ValueAsync("user.name"), await git.ValueAsync("user.email"));
        var list = await git.RunAsync("remote", "-v");
        list.EnsureSuccess("Unable to list the remotes.");
        var remotes = RemoteList.PushUrls(list.StandardOutput)
            .Select(remote => (remote.Name, Url: RemoteUrls.Parse(remote.Url), Raw: remote.Url))
            .ToList();
        var ssh = remotes.Any(remote => remote.Url.Transport == RemoteTransport.Ssh)
            ? await _ssh.ResolveAsync(repositoryPath, executable, cancellationToken)
            : null;

        var resolved = new Dictionary<(string?, string?, int?), (SshResolution?, string?)>();
        IReadOnlyList<StoredLogin>? stored = null;
        var identities = new List<RemoteIdentity>();
        foreach (var (name, url, raw) in remotes)
        {
            if (url.Transport == RemoteTransport.Ssh && ssh is not null)
            {
                var key = (url.User, url.Host, url.Port);
                var (resolution, problem) = resolved.TryGetValue(key, out var known)
                    ? known
                    : resolved[key] = await _hosts.ResolveAsync(ssh, url, repositoryPath, cancellationToken);
                identities.Add(new RemoteIdentity(name, url, resolution, problem, null));
            }
            else
            {
                var https = url.Transport == RemoteTransport.Https ? await git.HttpsAsync(raw, url, stored ??= _logins.Read()) : null;
                identities.Add(new RemoteIdentity(name, url, null, null, https));
            }
        }

        return new RepositoryIdentity(author, identities, ssh);
    }

    public async Task<SshHostLookup> ResolveHostAsync(string alias, string? repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        // Outside a repository Git reads global and system config only; the home folder is a safe place to run it.
        var directory = repositoryPath ?? _environment.Get("HOME") ?? _environment.Get("USERPROFILE") ?? Environment.CurrentDirectory;
        var ssh = await _ssh.ResolveAsync(directory, executable, cancellationToken);
        var (resolution, problem) = await _hosts.ResolveAsync(ssh, RemoteUrls.Parse($"ssh://{alias.Trim()}/"), directory, cancellationToken);
        return new SshHostLookup(resolution, problem);
    }

    public Task<ConnectionCheck> CheckAsync(string repositoryPath, RemoteIdentity remote, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        _checker.CheckAsync(repositoryPath, remote, executable, cancellationToken);

    public async Task ApplyAsync(string repositoryPath, IdentitySwitchPlan plan, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var git = new Reader(this, repositoryPath, executable, cancellationToken);
        foreach (var change in plan.Author)
        {
            (await git.RunAsync("config", "--local", change.Key, change.To)).EnsureSuccess($"Git could not set {change.Key}.");
        }

        foreach (var remote in plan.Remotes.Where(remote => remote.IsChanged))
        {
            var result = await git.RunAsync("remote", "set-url", remote.Remote, remote.To!);
            if (result.ExitCode != 0)
            {
                var missing = result.StandardError.Contains("No such remote", StringComparison.OrdinalIgnoreCase);
                throw new GitCommandException(
                    missing ? $"The remote {remote.Remote} no longer exists, so its URL was not changed. The changes listed before it were made." : $"Git could not change the URL of {remote.Remote}.",
                    result,
                    isRefusal: missing);
            }
        }
    }

    // One read's Git calls, all with the identity environment.
    private sealed class Reader(GitIdentityService service, string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        public Task<GitCommandResult> RunAsync(params string[] arguments) =>
            service._runner.RunWithEnvironmentAsync(executable.ExecutablePath, repositoryPath, arguments, service._environment.Overrides, cancellationToken);

        // Exit 1 means "not set". Git before 2.26 rejects --show-scope (usage error, 129): read the origin alone.
        public async Task<ConfigValue?> ValueAsync(string key)
        {
            var scoped = await RunAsync("config", "--show-scope", "--show-origin", "--get", key);
            if (scoped.ExitCode is 0 or 1)
            {
                return scoped.ExitCode == 0 ? ConfigValue.Parse(scoped.StandardOutput) : null;
            }

            var plain = await RunAsync("config", "--show-origin", "--get", key);
            return plain.ExitCode == 0 ? ConfigValue.Parse(plain.StandardOutput, withScope: false) : null;
        }

        public async Task<HttpsLogin> HttpsAsync(string rawUrl, RemoteUrl url, IReadOnlyList<StoredLogin> stored)
        {
            var helper = await RunAsync("config", "--get-urlmatch", "credential.helper", rawUrl);
            var usePath = await RunAsync("config", "--type=bool", "--get-urlmatch", "credential.usehttppath", rawUrl);
            var useHttpPath = usePath.ExitCode == 0 && usePath.StandardOutput.Trim() == "true";
            var helperName = helper.ExitCode == 0 && helper.StandardOutput.Trim() is { Length: > 0 } name ? name : null;
            return new HttpsLogin(helperName, useHttpPath, StoredLogins.Matching(stored, url, useHttpPath));
        }
    }
}
