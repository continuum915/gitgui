using GitGui.Application.Abstractions;
using GitGui.Application.Identity;
using GitGui.Application.Operations;
using GitGui.Domain.Identity;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>
/// Switching identity against real Git: a switch writes the author and remote URLs to the repository's own config
/// and nothing else. Git runs with a temporary HOME and global config, so the machine's own are never read or written.
/// </summary>
public sealed class IdentitySwitchTests : IDisposable
{
    private const string GlobalText = "[user]\n\tname = Global Name\n\temail = global@example.com\n";

    private static readonly SavedIdentity Work = new("work", "Work Name", "work@example.com",
        [new IdentityRoute("GitHub", "github.com-work", null), new IdentityRoute("Azure DevOps", null, "octocat")]);

    private static readonly SavedIdentity Personal = new("personal", "Personal Name", "me@example.com", [new IdentityRoute("GitHub", "github.com", null)]);

    private readonly string _home = Path.Combine(Path.GetTempPath(), $"gitgui-home-{Guid.NewGuid():N}");

    public IdentitySwitchTests()
    {
        Directory.CreateDirectory(_home);
        File.WriteAllText(GlobalConfig, GlobalText);
    }

    private string GlobalConfig => Path.Combine(_home, ".gitconfig");

    private GitIdentityService Service() => new(
        new GitProcessRunner(),
        new NoLogins(),
        new IdentityEnvironment(new Dictionary<string, string>
        {
            ["HOME"] = _home,
            ["GIT_CONFIG_GLOBAL"] = GlobalConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_SSH_COMMAND"] = "",
            ["GIT_SSH"] = "",
        }));

    private async Task<IdentitySwitchPlan> PlanAsync(TempRepo repo, SavedIdentity saved) =>
        IdentitySwitchPlan.For(await Service().ReadAsync(repo.Root, repo.Executable), saved);

    [Fact]
    public async Task A_github_ssh_remote_switches_to_the_alias_and_back_and_only_the_repositorys_config_changes()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", "git@github.com:acme/api.git");

        await Service().ApplyAsync(repo.Root, await PlanAsync(repo, Work), repo.Executable);

        Assert.Equal("git@github.com-work:acme/api.git", (await repo.GitAsync("remote", "get-url", "origin")).Trim());
        Assert.Equal("Work Name", (await repo.GitAsync("config", "--local", "user.name")).Trim());
        Assert.Equal("work@example.com", (await repo.GitAsync("config", "--local", "user.email")).Trim());
        Assert.Equal(GlobalText, File.ReadAllText(GlobalConfig));

        await Service().ApplyAsync(repo.Root, await PlanAsync(repo, Personal), repo.Executable);

        Assert.Equal("git@github.com:acme/api.git", (await repo.GitAsync("remote", "get-url", "origin")).Trim());
        Assert.Equal("me@example.com", (await repo.GitAsync("config", "--local", "user.email")).Trim());
        Assert.Equal(GlobalText, File.ReadAllText(GlobalConfig));
    }

    [Fact]
    public async Task An_https_remote_gets_the_user_name_and_another_service_is_left_alone()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", "https://dev.azure.com/octocat/tools/_git/app");
        await repo.GitAsync("remote", "add", "lab", "https://gitlab.com/acme/api.git");

        var plan = await PlanAsync(repo, Work);
        await Service().ApplyAsync(repo.Root, plan, repo.Executable);

        Assert.Equal("https://octocat@dev.azure.com/octocat/tools/_git/app", (await repo.GitAsync("remote", "get-url", "origin")).Trim());
        Assert.Equal("https://gitlab.com/acme/api.git", (await repo.GitAsync("remote", "get-url", "lab")).Trim());
        Assert.Equal("work has no HTTPS connection for GitLab.", plan.Remotes.Single(remote => remote.Remote == "lab").Reason);
    }

    [Fact]
    public async Task A_remote_removed_after_the_plan_was_made_is_a_refusal()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.GitAsync("remote", "add", "origin", "git@github.com:acme/api.git");
        var plan = await PlanAsync(repo, Work);
        await repo.GitAsync("remote", "remove", "origin");

        var error = await Assert.ThrowsAsync<GitGui.Domain.Git.GitCommandException>(() => Service().ApplyAsync(repo.Root, plan, repo.Executable));

        Assert.True(error.IsRefusal);
        Assert.StartsWith("The remote origin no longer exists", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rebase_in_progress_is_refused_and_nothing_is_written()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("remote", "add", "origin", "git@github.com:acme/api.git");
        await CommitAsync(repo, "c.txt", "base\n");
        await repo.GitAsync("switch", "-q", "-c", "topic");
        await CommitAsync(repo, "c.txt", "topic\n");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "c.txt", "main\n");
        await repo.GitAsync("switch", "-q", "topic");
        Assert.NotEqual(0, (await repo.TryGitAsync("rebase", "main")).ExitCode);
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(repo.Root);
        var workflow = new IdentityWorkflow(stack.Sessions, Service(), new MutationRunner(stack.Coordinator, stack.Sessions), stack.Coordinator);

        var outcome = await workflow.SwitchAsync(new SwitchIdentityRequest(snapshot.Session.Id, snapshot.Revision, await PlanAsync(repo, Work)));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("A rebase is in progress. Finish it, or abort it from the bar above, before switching identity.", outcome.Message);
        Assert.Equal("git@github.com:acme/api.git", (await repo.GitAsync("remote", "get-url", "origin")).Trim());
        Assert.NotEqual("work@example.com", (await repo.TryGitAsync("config", "--local", "user.email")).StandardOutput.Trim());
    }

    [Fact]
    public async Task Through_the_workflow_a_switch_reports_what_it_did()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("remote", "add", "origin", "git@github.com:acme/api.git");
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(repo.Root);
        var workflow = new IdentityWorkflow(stack.Sessions, Service(), new MutationRunner(stack.Coordinator, stack.Sessions), stack.Coordinator);

        var outcome = await workflow.SwitchAsync(new SwitchIdentityRequest(snapshot.Session.Id, snapshot.Revision, await PlanAsync(repo, Work)));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal($"{Path.GetFileName(repo.Root)} now commits and pushes as work", outcome.Message);
        Assert.Equal("git@github.com-work:acme/api.git", (await repo.GitAsync("remote", "get-url", "origin")).Trim());
    }

    [Fact]
    public async Task Ls_remote_over_file_urls_accepts_a_bare_repository_and_names_a_missing_one()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _ = local;
        using var __ = origin;
        var url = new Uri(origin.Root).AbsoluteUri;
        await local.GitAsync("remote", "set-url", "origin", url);
        await local.GitAsync("remote", "add", "gone", url.Replace(".git", "-gone.git", StringComparison.Ordinal));
        var identity = await Service().ReadAsync(local.Root, local.Executable);

        var accepted = await Service().CheckAsync(local.Root, identity.Remotes.Single(remote => remote.Name == "origin"), local.Executable);
        var missing = await Service().CheckAsync(local.Root, identity.Remotes.Single(remote => remote.Name == "gone"), local.Executable);

        Assert.Equal((true, null, "Connected: the server accepted the sign-in and listed the branches."), (accepted.Accepted, accepted.Account, accepted.Message));
        Assert.Contains("refs/heads/main", accepted.Details, StringComparison.Ordinal);
        Assert.False(missing.Accepted);
        Assert.Equal("The repository was not found, or this account cannot see it.", missing.Message);
    }

    [Fact]
    public async Task Through_the_workflow_a_check_holds_the_operation_lock_and_releases_it()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _ = local;
        using var __ = origin;
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(local.Root);
        var workflow = new IdentityWorkflow(stack.Sessions, Service(), new MutationRunner(stack.Coordinator, stack.Sessions), stack.Coordinator);
        var remote = (await Service().ReadAsync(local.Root, local.Executable)).Remotes.Single();
        var busy = new List<string?>();
        stack.Coordinator.BusyChanged += (_, _) => busy.Add(stack.Coordinator.ActiveOperation);

        var check = await workflow.CheckAsync(snapshot.Session.Id, remote);

        Assert.True(check.Accepted, check.Message);
        Assert.Equal(["Checking origin", null], busy);
    }

    private static async Task CommitAsync(TempRepo repo, string path, string content)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", path);
        await repo.GitAsync("commit", "-q", "-m", content.Trim());
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_home, recursive: true);
        }
        catch (IOException)
        {
            // Temp cleanup is best effort.
        }
    }

    private sealed class NoLogins : IStoredLoginReader
    {
        public IReadOnlyList<StoredLogin> Read() => [];
    }
}
