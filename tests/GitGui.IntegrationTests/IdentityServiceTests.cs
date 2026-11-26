using GitGui.Application.Abstractions;
using GitGui.Domain.Identity;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>
/// Repository identity reads against real Git and the ssh it ships with. Every read runs with a temporary HOME holding
/// its own .gitconfig and .ssh/config, so the machine's own settings, keys and stored logins are never involved. Key
/// paths name files that do not exist: ssh -G only reports them.
/// </summary>
public sealed class IdentityServiceTests : IDisposable
{
    private const string SshConfig = """
        Host github.com-work
          HostName ssh.github.com
          Port 443
          User git
          IdentityFile ~/.ssh/id_dummy_work
          IdentitiesOnly yes

        Host plain.example.test
          IdentityFile ~/.ssh/id_dummy_plain
        """;

    private readonly string _home = Path.Combine(Path.GetTempPath(), $"gitgui-home-{Guid.NewGuid():N}");

    public IdentityServiceTests()
    {
        Directory.CreateDirectory(Path.Combine(_home, ".ssh"));
        File.WriteAllText(Path.Combine(_home, ".ssh", "config"), SshConfig);
        File.WriteAllText(GlobalConfig, """
            [user]
            	name = Global Name
            	email = global@example.com
            [credential]
            	helper = test-helper
            [credential "https://dev.azure.com"]
            	useHttpPath = true
            """);
    }

    private string GlobalConfig => Path.Combine(_home, ".gitconfig");

    // Git's global config and HOME point at the temporary folder; no system config; inherited ssh settings hidden.
    private GitIdentityService Service(params StoredLogin[] stored) => new(
        new GitProcessRunner(),
        new FixedLogins(stored),
        new IdentityEnvironment(new Dictionary<string, string>
        {
            ["HOME"] = _home,
            ["GIT_CONFIG_GLOBAL"] = GlobalConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_SSH_COMMAND"] = "",
            ["GIT_SSH"] = "",
        }));

    [Fact]
    public async Task The_author_comes_from_the_repository_or_from_global_config_with_its_file()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.GitAsync("config", "--unset", "user.email");

        var identity = await Service().ReadAsync(repo.Root, repo.Executable);

        Assert.Equal(new ConfigValue("Test User", new ConfigOrigin(ConfigScope.Local, ".git/config")), identity.Author.Name);
        Assert.Equal("global@example.com", identity.Author.Email!.Value);
        Assert.Equal(ConfigScope.Global, identity.Author.Email.Origin.Scope);
        Assert.Equal(Path.GetFullPath(GlobalConfig), Path.GetFullPath(identity.Author.Email.Origin.File));
        Assert.Empty(identity.Remotes);
        Assert.Null(identity.Ssh);
    }

    [Fact]
    public async Task Two_remotes_on_different_hosts_show_the_ssh_alias_and_the_stored_https_login()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // OpenSSH elsewhere takes its home from the user database, not HOME, and would read the real config
        }

        using var repo = await TempRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", "git@github.com-work:work/app.git");
        await repo.GitAsync("remote", "add", "azure", "https://contoso@dev.azure.com/contoso/tools/_git/app");

        var identity = await Service(new StoredLogin("git:https://dev.azure.com/contoso", "someone@example.com")).ReadAsync(repo.Root, repo.Executable);

        Assert.Equal(SshSource.Default, identity.Ssh!.Source);
        Assert.EndsWith(Path.Combine("usr", "bin", "ssh.exe"), identity.Ssh.Program, StringComparison.OrdinalIgnoreCase);
        var origin = identity.Remotes.Single(remote => remote.Name == "origin");
        Assert.Null(origin.SshProblem);
        Assert.Equal(("github.com-work", "ssh.github.com", 443, "git", true), (origin.Ssh!.HostAlias, origin.Ssh.HostName, origin.Ssh.Port, origin.Ssh.User, origin.Ssh.IdentitiesOnly));
        Assert.Equal(["~/.ssh/id_dummy_work"], origin.Ssh.IdentityFiles);

        var azure = identity.Remotes.Single(remote => remote.Name == "azure");
        Assert.Equal(RemoteTransport.Https, azure.Url.Transport);
        Assert.Equal(("test-helper", true), (azure.Https!.CredentialHelper, azure.Https.UseHttpPath));
        Assert.Equal(["someone@example.com"], azure.Https.StoredUserNames);
    }

    [Fact]
    public async Task Core_ssh_command_is_the_ssh_git_uses_and_its_own_options_apply()
    {
        using var repo = await TempRepo.CreateAsync();
        var config = Path.Combine(_home, "other-config").Replace('\\', '/');
        File.WriteAllText(config, "Host *\n  Port 2222\n  IdentityFile ~/.ssh/id_from_command\n  IdentitiesOnly yes\n");
        await repo.GitAsync("config", "core.sshCommand", $"ssh -F '{config}'");
        await repo.GitAsync("remote", "add", "origin", "ssh://me@plain.example.test/srv/app.git");

        var identity = await Service().ReadAsync(repo.Root, repo.Executable);

        Assert.Equal(SshSource.CoreSshCommand, identity.Ssh!.Source);
        Assert.Equal(["-F", config], identity.Ssh.Arguments);
        var origin = identity.Remotes.Single();
        Assert.Equal(("plain.example.test", 2222, "me", true), (origin.Ssh!.HostName, origin.Ssh.Port, origin.Ssh.User, origin.Ssh.IdentitiesOnly));
        Assert.Equal(["~/.ssh/id_from_command"], origin.Ssh.IdentityFiles);
    }

    [Fact]
    public async Task An_ssh_that_cannot_run_is_reported_on_the_remote_and_the_rest_still_reads()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.GitAsync("config", "core.sshCommand", "no-such-ssh-program-gitgui");
        await repo.GitAsync("remote", "add", "origin", "git@github.com:o/r.git");
        await repo.GitAsync("remote", "add", "disk", repo.Root);

        var identity = await Service().ReadAsync(repo.Root, repo.Executable);

        var origin = identity.Remotes.Single(remote => remote.Name == "origin");
        Assert.Null(origin.Ssh);
        Assert.Contains("no-such-ssh-program-gitgui", origin.SshProblem, StringComparison.Ordinal);
        Assert.Equal(RemoteTransport.Local, identity.Remotes.Single(remote => remote.Name == "disk").Url.Transport);
        Assert.Equal("Test User", identity.Author.Name!.Value);
    }

    [Fact]
    public async Task A_password_in_a_url_never_leaves_the_service_and_push_url_and_instead_of_are_applied()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", "https://octocat:s3cret-value@dev.azure.com/contoso/p/_git/r");
        await repo.GitAsync("remote", "add", "work", "git@github.com:work/app.git");
        await repo.GitAsync("config", "remote.work.pushurl", "gh-work:work/app.git");
        await repo.GitAsync("config", "url.git@github.com-work:.insteadOf", "gh-work:");

        var identity = await Service().ReadAsync(repo.Root, repo.Executable);

        var origin = identity.Remotes.Single(remote => remote.Name == "origin");
        Assert.Equal(("https://octocat@dev.azure.com/contoso/p/_git/r", "octocat"), (origin.Url.Text, origin.Url.User));
        Assert.All(identity.Remotes, remote => Assert.DoesNotContain("s3cret", remote.Url.Text, StringComparison.Ordinal));
        Assert.Equal("github.com-work", identity.Remotes.Single(remote => remote.Name == "work").Url.Host);
    }

    [Fact]
    public async Task A_host_alias_resolves_through_the_temporary_ssh_config_outside_any_repository()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // as above: elsewhere OpenSSH would read the real config
        }

        using var repo = await TempRepo.CreateAsync();

        var lookup = await Service().ResolveHostAsync("github.com-work", null, repo.Executable);

        Assert.Null(lookup.Problem);
        Assert.Equal(("ssh.github.com", 443, "git"), (lookup.Resolution!.HostName, lookup.Resolution.Port, lookup.Resolution.User));
        Assert.Equal(["~/.ssh/id_dummy_work"], lookup.Resolution.IdentityFiles);
    }

    [Fact]
    public async Task An_unusable_ssh_makes_the_lookup_say_why()
    {
        using var repo = await TempRepo.CreateAsync();
        // The fixture's config has no final newline.
        File.AppendAllText(GlobalConfig, "\n[core]\n\tsshCommand = \"C:/no/such/ssh.exe\"\n");

        var lookup = await Service().ResolveHostAsync("github.com-work", null, repo.Executable);

        Assert.Null(lookup.Resolution);
        Assert.Contains("C:/no/such/ssh.exe", lookup.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ssh_config_reader_lists_the_temporary_homes_aliases_and_nothing_when_there_is_no_config()
    {
        var environment = new IdentityEnvironment(new Dictionary<string, string> { ["HOME"] = _home });

        var hosts = new SshConfigReader(environment).ReadHosts();

        Assert.Equal([("github.com-work", "~/.ssh/id_dummy_work"), ("plain.example.test", "~/.ssh/id_dummy_plain")],
            hosts.Select(host => (host.Alias, string.Join("|", host.IdentityFiles))));
        var empty = Directory.CreateDirectory(Path.Combine(_home, "empty")).FullName;
        Assert.Empty(new SshConfigReader(new IdentityEnvironment(new Dictionary<string, string> { ["HOME"] = empty })).ReadHosts());
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_home, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FixedLogins(IReadOnlyList<StoredLogin> logins) : IStoredLoginReader
    {
        public IReadOnlyList<StoredLogin> Read() => logins;
    }
}
