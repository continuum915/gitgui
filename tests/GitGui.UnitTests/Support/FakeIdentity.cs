using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.UnitTests.Support;

/// <summary>Identity reads for the view model and UI tests: returns <see cref="Identity"/>, or throws <see cref="Failure"/>.</summary>
internal sealed class FakeIdentity : IGitIdentityService
{
    public static readonly SshProgram GitSsh = new(@"C:\Program Files\Git\usr\bin\ssh.exe", [], SshSource.Default);

    /// <summary>The sample repository's: a local author and origin on GitHub over SSH with one key.</summary>
    public RepositoryIdentity Identity { get; set; } = new(
        new GitAuthor(Local("Test User"), Local("test@example.com")),
        [Ssh("origin", "git@github.com:example/ledger-service.git", "github.com", "github.com", 22, "~/.ssh/id_ed25519")],
        GitSsh);

    public Exception? Failure { get; set; }

    public Func<CancellationToken, Task>? Hook { get; set; }

    public int ReadCalls { get; private set; }

    /// <summary>Identities by repository path, for detection over the recent list; <see cref="Identity"/> for any other path.</summary>
    public Dictionary<string, RepositoryIdentity> ByPath { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>ssh -G problems by host alias; any other alias resolves to itself (to ssh.github.com for github.com-* aliases).</summary>
    public Dictionary<string, string> HostProblems { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ResolvedHosts { get; } = [];

    /// <summary>Switches applied, in order; each also changes <see cref="Identity"/> as Git would.</summary>
    public List<IdentitySwitchPlan> Applied { get; } = [];

    public Exception? ApplyFailure { get; set; }

    /// <summary>What a connection check answers; a hook can hold it to test progress and Cancel.</summary>
    public ConnectionCheck Check { get; set; } = new(true, "Test User", "Authenticated as Test User");

    public Func<CancellationToken, Task>? CheckHook { get; set; }

    public List<string> Checked { get; } = [];

    public static ConfigValue Local(string value) => new(value, new ConfigOrigin(ConfigScope.Local, ".git/config"));

    public static ConfigValue Global(string value) => new(value, new ConfigOrigin(ConfigScope.Global, "C:/Users/test/.gitconfig"));

    public static RemoteIdentity Ssh(string name, string url, string alias, string hostName, int port, params string[] keys) =>
        new(name, RemoteUrls.Parse(url), new SshResolution(alias, hostName, port, "git", new SshKeys(keys, true)), null, null);

    public static RemoteIdentity Https(string name, string url, string? helper, params string[] logins) =>
        new(name, RemoteUrls.Parse(url), null, null, new HttpsLogin(helper, false, logins));

    public async Task<RepositoryIdentity> ReadAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ReadCalls++;
        if (Hook is not null)
        {
            await Hook(cancellationToken);
        }

        return Failure is not null ? throw Failure : ByPath.GetValueOrDefault(repositoryPath, Identity);
    }

    public async Task<ConnectionCheck> CheckAsync(string repositoryPath, RemoteIdentity remote, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        Checked.Add(remote.Name);
        if (CheckHook is not null)
        {
            await CheckHook(cancellationToken);
        }

        return Check;
    }

    public Task ApplyAsync(string repositoryPath, IdentitySwitchPlan plan, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (ApplyFailure is not null)
        {
            return Task.FromException(ApplyFailure);
        }

        Applied.Add(plan);
        ConfigValue? Set(string key, ConfigValue? current) => plan.Author.FirstOrDefault(change => change.Key == key) is { } change ? Local(change.To) : current;
        Identity = Identity with
        {
            Author = new GitAuthor(Set("user.name", Identity.Author.Name), Set("user.email", Identity.Author.Email)),
            Remotes = [.. Identity.Remotes.Select(remote => plan.Remotes.FirstOrDefault(change => change.Remote == remote.Name && change.IsChanged) is { } change
                ? remote with { Url = RemoteUrls.Parse(change.To!) }
                : remote)],
        };
        return Task.CompletedTask;
    }

    public Task<SshHostLookup> ResolveHostAsync(string alias, string? repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ResolvedHosts.Add(alias);
        if (HostProblems.TryGetValue(alias, out var problem))
        {
            return Task.FromResult(new SshHostLookup(null, problem));
        }

        var hostName = alias.StartsWith("github.com-", StringComparison.OrdinalIgnoreCase) ? "ssh.github.com" : alias;
        return Task.FromResult(new SshHostLookup(new SshResolution(alias, hostName, 22, "git", new SshKeys([], false)), null));
    }
}

/// <summary>~/.ssh/config hosts for detection tests.</summary>
internal sealed class FakeSshConfig : ISshConfigReader
{
    public List<SshConfigHost> Hosts { get; } = [];

    public IReadOnlyList<SshConfigHost> ReadHosts() => Hosts;
}
