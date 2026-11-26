using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Setting, changing and stopping an upstream through the real stack over real Git.</summary>
public sealed class BranchUpstreamScenarioTests
{
    private static async Task<OperationOutcome> SetAsync(RealStack stack, string name, string? remoteBranch)
    {
        var current = stack.Sessions.Current!;
        return await stack.BranchEdits.SetUpstreamAsync(new SetUpstreamRequest(current.Session.Id, current.Revision, name, remoteBranch));
    }

    private static async Task<string?> ConfigAsync(TempRepo repo, string key)
    {
        var result = await repo.TryGitAsync("config", key);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    // origin has main, feature and other; the local repository has the branch "topic", which tracks nothing.
    private static async Task<(TempRepo Local, TempRepo Origin, RealStack Stack)> SetUpAsync()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        await local.GitAsync("push", "-q", "origin", "main:feature", "main:other");
        await local.GitAsync("fetch", "-q", "origin");
        await local.GitAsync("branch", "topic");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        return (local, origin, stack);
    }

    [Fact]
    public async Task A_branch_that_is_not_checked_out_is_set_changed_and_unset()
    {
        var (local, origin, stack) = await SetUpAsync();
        using var _1 = local;
        using var _2 = origin;

        var set = await SetAsync(stack, "topic", "origin/feature");
        Assert.True(set.IsSuccess, set.Message);
        Assert.Equal("topic now tracks origin/feature", set.Message);
        Assert.Equal("origin", await ConfigAsync(local, "branch.topic.remote"));
        Assert.Equal("refs/heads/feature", await ConfigAsync(local, "branch.topic.merge"));
        Assert.Equal("main", stack.Sessions.Current!.Status.Branch.Head);

        var changed = await SetAsync(stack, "topic", "origin/other");
        Assert.True(changed.IsSuccess, changed.Message);
        Assert.Equal("refs/heads/other", await ConfigAsync(local, "branch.topic.merge"));
        var listed = await stack.BranchEdits.ListAsync(stack.Sessions.Current!);
        Assert.Equal("origin/other", BranchRefusals.Local(listed, "topic")!.Upstream);

        var stopped = await SetAsync(stack, "topic", null);
        Assert.True(stopped.IsSuccess, stopped.Message);
        Assert.Equal("topic no longer tracks an upstream", stopped.Message);
        Assert.Null(await ConfigAsync(local, "branch.topic.remote"));
        Assert.Null(await ConfigAsync(local, "branch.topic.merge"));

        var again = await SetAsync(stack, "topic", null);
        Assert.Equal(OperationStatus.Rejected, again.Status);
        Assert.Contains("does not track an upstream", again.Message);
    }

    [Fact]
    public async Task The_current_branchs_upstream_changes_the_status()
    {
        var (local, origin, stack) = await SetUpAsync();
        using var _1 = local;
        using var _2 = origin;

        var outcome = await SetAsync(stack, "main", "origin/feature");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("origin/feature", stack.Sessions.Current!.Status.Branch.Upstream);
    }

    [Fact]
    public async Task A_branch_checked_out_in_another_worktree_gets_its_upstream()
    {
        var (local, origin, stack) = await SetUpAsync();
        using var _1 = local;
        using var _2 = origin;
        var linked = Path.Combine(Path.GetTempPath(), $"gitgui-it-wt-{Guid.NewGuid():N}");
        await local.GitAsync("worktree", "add", "-q", linked, "topic");
        try
        {
            await stack.Sessions.RefreshAsync();

            var outcome = await SetAsync(stack, "topic", "origin/feature");

            Assert.True(outcome.IsSuccess, outcome.Message);
            var shown = await new GitProcessRunner().RunAsync(local.Executable.ExecutablePath, linked, ["rev-parse", "--abbrev-ref", "@{upstream}"]);
            Assert.Equal("origin/feature", shown.StandardOutput.Trim());
        }
        finally
        {
            await local.TryGitAsync("worktree", "remove", "--force", linked);
        }
    }

    [Fact]
    public async Task A_pruned_remote_branch_is_refused_up_front()
    {
        var (local, origin, stack) = await SetUpAsync();
        using var _1 = local;
        using var _2 = origin;
        await origin.GitAsync("branch", "-D", "feature");
        await local.GitAsync("fetch", "-q", "--prune", "origin");

        var outcome = await SetAsync(stack, "topic", "origin/feature");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("origin/feature no longer exists. Fetch to update the remote branches.", outcome.Message);
        Assert.Null(await ConfigAsync(local, "branch.topic.merge"));
    }

    [Fact]
    public async Task A_local_branch_named_like_the_remote_branch_does_not_win()
    {
        var (local, origin, stack) = await SetUpAsync();
        using var _1 = local;
        using var _2 = origin;
        await local.GitAsync("branch", "origin/feature"); // refs/heads/origin/feature: plain "origin/feature" would resolve to it
        await stack.Sessions.RefreshAsync();

        var outcome = await SetAsync(stack, "topic", "origin/feature");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("origin", await ConfigAsync(local, "branch.topic.remote"));
        Assert.Equal("refs/heads/feature", await ConfigAsync(local, "branch.topic.merge"));
    }

    [Fact]
    public async Task The_service_reports_gits_refusals_and_never_takes_an_option()
    {
        var (local, origin, stack) = await SetUpAsync();
        using var _1 = local;
        using var _2 = origin;
        var service = new GitBranchChangeService(new GitProcessRunner());

        var missing = await Assert.ThrowsAsync<GitCommandException>(() => service.SetUpstreamAsync(local.Root, "topic", "origin/nope", local.Executable));
        var untracked = await Assert.ThrowsAsync<GitCommandException>(() => service.SetUpstreamAsync(local.Root, "topic", null, local.Executable));

        Assert.True(missing.IsRefusal);
        Assert.Contains("nope", missing.Details);
        Assert.True(untracked.IsRefusal);
        Assert.Contains("no upstream", untracked.Details);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetUpstreamAsync(local.Root, "--all", "origin/main", local.Executable));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetUpstreamAsync(local.Root, "topic", "-x", local.Executable));
        Assert.NotNull(stack.Sessions.Current);
    }
}
