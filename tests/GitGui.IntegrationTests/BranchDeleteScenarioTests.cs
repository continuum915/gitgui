using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>
/// Deleting branches through the real stack: plain deletes only take merged branches, the force delete takes what the
/// dialog listed, and the tip stays recoverable.
/// </summary>
public sealed class BranchDeleteScenarioTests
{
    private static async Task<BranchDeleteResult> DeleteAsync(RealStack stack, TempRepo repo, string name, bool force = false)
    {
        var current = stack.Sessions.Current!;
        var tip = await TipAsync(repo, name);
        return await stack.BranchDeletes.DeleteAsync(new DeleteBranchRequest(current.Session.Id, current.Revision, name, tip, force));
    }

    private static async Task<string> TipAsync(TempRepo repo, string name) => (await repo.GitAsync("rev-parse", $"refs/heads/{name}")).Trim();

    private static async Task<bool> ExistsAsync(TempRepo repo, string name) =>
        (await repo.TryGitAsync("rev-parse", "--verify", "--quiet", $"refs/heads/{name}")).ExitCode == 0;

    private static async Task CommitAsync(TempRepo repo, string file, string message)
    {
        repo.Write(file, message + "\n");
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    // A branch with commits nowhere else, then back on main.
    private static async Task UnmergedAsync(TempRepo repo, string branch, int commits)
    {
        await repo.GitAsync("switch", "-q", "-c", branch);
        for (var index = 1; index <= commits; index++)
        {
            await CommitAsync(repo, $"{branch.Replace('/', '-')}-{index}.txt", $"{branch} work {index}");
        }

        await repo.GitAsync("switch", "-q", "main");
    }

    private static async Task<GitGui.Domain.Git.GitBranchLoss> OnlyHereAsync(TempRepo repo, string name) =>
        await new GitBranchService(new GitProcessRunner()).OnlyHereAsync(repo.Root, name, await TipAsync(repo, name), repo.Executable);

    [Fact]
    public async Task Only_here_counts_the_commits_of_an_unmerged_branch_newest_first()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await UnmergedAsync(repo, "feature/only", 2);

        var loss = await OnlyHereAsync(repo, "feature/only");

        // --exclude with the short name keeps the branch itself out of --branches; otherwise this would be 0.
        Assert.Equal(2, loss.Count);
        Assert.Equal(["feature/only work 2", "feature/only work 1"], loss.Sample.Select(commit => commit.Subject));
        Assert.Equal(await TipAsync(repo, "feature/only"), loss.Sample[0].Id);
    }

    [Fact]
    public async Task Only_here_lists_ten_and_counts_them_all()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await UnmergedAsync(repo, "many", 12);

        var loss = await OnlyHereAsync(repo, "many");

        Assert.Equal(12, loss.Count);
        Assert.Equal(10, loss.Sample.Count);
        Assert.Equal(2, loss.More);
    }

    [Fact]
    public async Task Only_here_is_zero_for_commits_also_on_a_tag_a_remote_branch_or_another_branch()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await UnmergedAsync(repo, "tagged", 1);
        await repo.GitAsync("tag", "v1", "tagged");
        await UnmergedAsync(repo, "pushed", 1);
        await repo.GitAsync("update-ref", "refs/remotes/origin/pushed", "refs/heads/pushed");
        await UnmergedAsync(repo, "shared", 1);
        await repo.GitAsync("branch", "copy", "shared");

        Assert.Equal(0, (await OnlyHereAsync(repo, "tagged")).Count);
        Assert.Equal(0, (await OnlyHereAsync(repo, "pushed")).Count);
        Assert.Equal(0, (await OnlyHereAsync(repo, "shared")).Count);
        Assert.Empty((await OnlyHereAsync(repo, "shared")).Sample);
    }

    [Fact]
    public async Task A_merged_branch_is_deleted_and_the_message_lets_you_bring_it_back()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "done");
        var tip = (await repo.GitAsync("rev-parse", "done")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var result = await DeleteAsync(stack, repo, "done");

        Assert.True(result.Outcome.IsSuccess, result.Outcome.Message);
        Assert.False(await ExistsAsync(repo, "done"));
        Assert.Contains($"git branch done {tip}", result.Outcome.Message);

        await repo.GitAsync("branch", "done", tip);
        Assert.True(await ExistsAsync(repo, "done"));
    }

    [Fact]
    public async Task An_unmerged_branch_is_refused_by_git_and_stays_then_force_delete_removes_ref_config_and_reflog()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await UnmergedAsync(repo, "wip", 3);
        await repo.GitAsync("config", "branch.wip.description", "notes");
        var tip = await TipAsync(repo, "wip");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var plain = await DeleteAsync(stack, repo, "wip");

        Assert.Equal(OperationStatus.Rejected, plain.Outcome.Status);
        Assert.True(plain.GitRefused);
        Assert.Contains("nothing was changed", plain.Outcome.Message);
        Assert.Contains("wip", plain.Outcome.Details);
        Assert.Equal(tip, await TipAsync(repo, "wip"));

        var forced = await DeleteAsync(stack, repo, "wip", force: true);

        Assert.True(forced.Outcome.IsSuccess, forced.Outcome.Message);
        Assert.Equal($"Deleted branch wip (it pointed at {tip[..8]}; 3 commits now unreachable). To get it back, run: git branch wip {tip}", forced.Outcome.Message);
        Assert.False(await ExistsAsync(repo, "wip"));
        Assert.NotEqual(0, (await repo.TryGitAsync("config", "--get", "branch.wip.description")).ExitCode);
        Assert.NotEqual(0, (await repo.TryGitAsync("reflog", "exists", "refs/heads/wip")).ExitCode);

        await repo.GitAsync("branch", "wip", tip);
        Assert.Equal(tip, await TipAsync(repo, "wip"));
    }

    [Fact]
    public async Task A_branch_merged_into_head_but_ahead_of_its_upstream_is_refused_then_deleted_anyway()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await local.GitAsync("switch", "-q", "-c", "up");
        await CommitAsync(local, "up-1.txt", "pushed");
        await local.GitAsync("push", "-q", "-u", "origin", "up");
        await CommitAsync(local, "up-2.txt", "not pushed");
        await local.GitAsync("switch", "-q", "main");
        await local.GitAsync("merge", "-q", "--ff-only", "up");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        var loss = await stack.BranchDeletes.LoadLossAsync(stack.Sessions.Current!, "up", await TipAsync(local, "up"));
        Assert.Equal(0, loss.Loss!.Count); // the plain dialog: everything is on main

        var plain = await DeleteAsync(stack, local, "up");

        Assert.True(plain.GitRefused);
        Assert.Contains("origin/up", plain.Outcome.Details);
        Assert.True(await ExistsAsync(local, "up"));

        var anyway = await DeleteAsync(stack, local, "up", force: true);

        Assert.True(anyway.Outcome.IsSuccess, anyway.Outcome.Message);
        Assert.DoesNotContain("unreachable", anyway.Outcome.Message);
        Assert.False(await ExistsAsync(local, "up"));
        Assert.NotEqual(0, (await local.TryGitAsync("config", "--get", "branch.up.remote")).ExitCode);
        Assert.Equal(0, (await local.TryGitAsync("rev-parse", "--verify", "--quiet", "refs/remotes/origin/up")).ExitCode);
    }

    [Fact]
    public async Task The_current_branch_is_refused_plain_or_forced()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var plain = await DeleteAsync(stack, repo, "main");
        var forced = await DeleteAsync(stack, repo, "main", force: true);

        Assert.Equal(OperationStatus.Rejected, plain.Outcome.Status);
        Assert.Equal(OperationStatus.Rejected, forced.Outcome.Status);
        Assert.False(forced.GitRefused);
        Assert.True(await ExistsAsync(repo, "main"));
    }

    [Fact]
    public async Task A_branch_checked_out_in_another_worktree_is_refused_with_the_path_even_forced()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var linked = Path.Combine(Path.GetTempPath(), $"gitgui-it-wt-{Guid.NewGuid():N}");
        await repo.GitAsync("worktree", "add", "-q", "-b", "elsewhere", linked);
        try
        {
            var stack = new RealStack();
            await stack.OpenAsync(repo.Root);

            var plain = await DeleteAsync(stack, repo, "elsewhere");
            var forced = await DeleteAsync(stack, repo, "elsewhere", force: true);

            Assert.Equal(OperationStatus.Rejected, plain.Outcome.Status);
            Assert.Contains("another worktree", plain.Outcome.Message);
            Assert.Equal(OperationStatus.Rejected, forced.Outcome.Status);
            Assert.Contains("another worktree", forced.Outcome.Message);
            Assert.True(await ExistsAsync(repo, "elsewhere"));
        }
        finally
        {
            await repo.TryGitAsync("worktree", "remove", "--force", linked);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_branch_that_moved_after_it_was_chosen_is_not_deleted(bool force)
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "topic");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var oldTip = (await repo.GitAsync("rev-parse", "topic")).Trim();
        await CommitAsync(repo, "x.txt", "x");
        await repo.GitAsync("branch", "-f", "topic", "main");
        await stack.Sessions.RefreshAsync();

        var result = await stack.BranchDeletes.DeleteAsync(new DeleteBranchRequest(stack.Sessions.Current!.Session.Id, stack.Sessions.Current.Revision, "topic", oldTip, force));

        Assert.Equal(OperationStatus.Rejected, result.Outcome.Status);
        Assert.Contains("has moved", result.Outcome.Message);
        Assert.True(await ExistsAsync(repo, "topic"));
    }

    [Fact]
    public async Task An_option_looking_name_never_reaches_git()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var service = new GitBranchChangeService(new GitProcessRunner());
        var reader = new GitBranchService(new GitProcessRunner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteMergedAsync(repo.Root, "-D", repo.Executable));
        await Assert.ThrowsAsync<ArgumentException>(() => service.ForceDeleteAsync(repo.Root, "--all", repo.Executable));
        await Assert.ThrowsAsync<ArgumentException>(() => reader.OnlyHereAsync(repo.Root, "--all", "abc", repo.Executable));
        await Assert.ThrowsAsync<ArgumentException>(() => reader.OnlyHereAsync(repo.Root, "main", "--all", repo.Executable));
    }
}
