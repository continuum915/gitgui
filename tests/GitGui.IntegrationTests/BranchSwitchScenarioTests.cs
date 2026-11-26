using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Switching branches through the real stack. Git decides about local changes and nothing is forced.</summary>
public sealed class BranchSwitchScenarioTests
{
    private static async Task<OperationOutcome> SwitchAsync(RealStack stack, string name)
    {
        var current = stack.Sessions.Current!;
        return await stack.BranchChanges.SwitchAsync(new SwitchBranchRequest(current.Session.Id, current.Revision, name));
    }

    private static async Task<string> HeadAsync(TempRepo repo) => (await repo.GitAsync("rev-parse", "--abbrev-ref", "HEAD")).Trim();

    [Fact]
    public async Task A_clean_switch_moves_head_and_the_snapshot_follows()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "topic");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await SwitchAsync(stack, "topic");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("topic", await HeadAsync(repo));
        Assert.Equal("topic", stack.Sessions.Current!.Status.Branch.Head);
    }

    [Fact]
    public async Task A_non_conflicting_change_comes_along_and_the_message_says_so()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "topic");
        repo.Write("README.md", "# readme\nmy edit\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await SwitchAsync(stack, "topic");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Contains("came with you", outcome.Message);
        Assert.Equal("# readme\nmy edit\n", repo.Read("README.md"));
        Assert.Equal("topic", await HeadAsync(repo));
    }

    [Fact]
    public async Task A_conflicting_change_is_refused_and_the_file_is_untouched()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("switch", "-q", "-c", "topic");
        repo.Write("README.md", "# readme on topic\n");
        await repo.GitAsync("commit", "-q", "-a", "-m", "topic edit");
        await repo.GitAsync("switch", "-q", "main");
        repo.Write("README.md", "my precious local edit\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await SwitchAsync(stack, "topic");

        Assert.False(outcome.IsSuccess);
        Assert.Contains("nothing was changed", outcome.Message);
        Assert.Equal("my precious local edit\n", repo.Read("README.md"));
        Assert.Equal("main", await HeadAsync(repo));
    }

    [Fact]
    public async Task A_branch_checked_out_in_another_worktree_is_refused_with_the_path()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var linked = Path.Combine(Path.GetTempPath(), $"gitgui-it-wt-{Guid.NewGuid():N}");
        await repo.GitAsync("worktree", "add", "-q", "-b", "elsewhere", linked);
        try
        {
            var stack = new RealStack();
            await stack.OpenAsync(repo.Root);

            var outcome = await SwitchAsync(stack, "elsewhere");

            Assert.Equal(OperationStatus.Rejected, outcome.Status);
            Assert.Contains("another worktree", outcome.Message);
            Assert.Equal("main", await HeadAsync(repo));
        }
        finally
        {
            await repo.TryGitAsync("worktree", "remove", "--force", linked);
        }
    }

    [Fact]
    public async Task A_merge_in_progress_is_refused()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("switch", "-q", "-c", "topic");
        repo.Write("README.md", "topic side\n");
        await repo.GitAsync("commit", "-q", "-a", "-m", "topic");
        await repo.GitAsync("switch", "-q", "main");
        repo.Write("README.md", "main side\n");
        await repo.GitAsync("commit", "-q", "-a", "-m", "main");
        await repo.GitAsync("branch", "other");
        await repo.TryGitAsync("merge", "topic");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await SwitchAsync(stack, "other");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("main", await HeadAsync(repo));
    }

    [Fact]
    public async Task A_remote_only_name_never_creates_a_local_branch()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("branch", "feature");
        await local.GitAsync("push", "-q", "origin", "feature");
        await local.GitAsync("branch", "-D", "feature");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await SwitchAsync(stack, "feature");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.DoesNotContain("feature", await local.GitAsync("branch", "--list", "feature"));
    }

    [Fact]
    public async Task An_option_looking_name_is_never_passed_to_git()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await SwitchAsync(stack, "--detach");

        Assert.False(outcome.IsSuccess);
        Assert.Equal("main", await HeadAsync(repo));
    }
}
