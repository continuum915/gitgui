using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Creating branches through the real stack, including names Git rejects.</summary>
public sealed class BranchCreateScenarioTests
{
    private static async Task<OperationOutcome> CreateAsync(RealStack stack, string name, bool switchToIt = true)
    {
        var current = stack.Sessions.Current!;
        return await stack.BranchChanges.CreateAsync(new CreateBranchRequest(current.Session.Id, current.Revision, name, switchToIt));
    }

    private static async Task<string> HeadAsync(TempRepo repo) => (await repo.GitAsync("rev-parse", "--abbrev-ref", "HEAD")).Trim();

    private static async Task<bool> ExistsAsync(TempRepo repo, string name) =>
        (await repo.TryGitAsync("rev-parse", "--verify", "--quiet", $"refs/heads/{name}")).ExitCode == 0;

    [Fact]
    public async Task Create_and_switch_makes_the_branch_at_head_and_checks_it_out()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await CreateAsync(stack, "feature/one");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("feature/one", await HeadAsync(repo));
        Assert.Equal("feature/one", stack.Sessions.Current!.Status.Branch.Head);
    }

    [Fact]
    public async Task Create_without_switching_leaves_head_alone()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await CreateAsync(stack, "later", switchToIt: false);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("main", await HeadAsync(repo));
        Assert.True(await ExistsAsync(repo, "later"));
    }

    [Fact]
    public async Task Local_changes_stay_in_place_when_creating_and_switching()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("README.md", "edited\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await CreateAsync(stack, "wip");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("edited\n", repo.Read("README.md"));
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("bad..name")]
    [InlineData("ends.lock")]
    [InlineData("tilde~1")]
    [InlineData("-leading")]
    [InlineData("@{-1}")]
    [InlineData("--detach")]
    public async Task Invalid_names_are_refused_before_anything_changes(string name)
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await CreateAsync(stack, name);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("main", await HeadAsync(repo));
        Assert.Equal("main", (await repo.GitAsync("branch", "--list")).Replace("*", string.Empty).Trim());
    }

    [Fact]
    public async Task An_existing_branch_is_never_reset()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "topic");
        repo.Write("more.txt", "x\n");
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", "more");
        var topicBefore = (await repo.GitAsync("rev-parse", "topic")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await CreateAsync(stack, "topic");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal(topicBefore, (await repo.GitAsync("rev-parse", "topic")).Trim());
        Assert.Equal("main", await HeadAsync(repo));
    }

    [Fact]
    public async Task Creating_from_a_detached_head_branches_at_the_detached_commit()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("checkout", "-q", "--detach");
        var commit = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await CreateAsync(stack, "rescued");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("rescued", await HeadAsync(repo));
        Assert.Equal(commit, (await repo.GitAsync("rev-parse", "rescued")).Trim());
    }

    [Fact]
    public async Task An_unborn_repository_asks_for_a_first_commit()
    {
        using var repo = await TempRepo.CreateAsync();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await CreateAsync(stack, "feature");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("first commit", outcome.Message);
    }

    [Fact]
    public async Task The_adapter_refuses_an_option_looking_name_even_if_called_directly()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var service = new GitBranchChangeService(new GitProcessRunner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(repo.Root, "--force", false, repo.Executable));
    }
}
