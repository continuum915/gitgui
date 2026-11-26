using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>A remote branch becomes a local tracking branch, through the real stack.</summary>
public sealed class RemoteCheckoutScenarioTests
{
    private static async Task<OperationOutcome> CheckOutAsync(RealStack stack, string remoteBranch, string localName)
    {
        var current = stack.Sessions.Current!;
        return await stack.BranchChanges.CheckOutRemoteAsync(new CheckOutRemoteRequest(current.Session.Id, current.Revision, remoteBranch, localName));
    }

    private static async Task<string> HeadAsync(TempRepo repo) => (await repo.GitAsync("rev-parse", "--abbrev-ref", "HEAD")).Trim();

    private static async Task<string?> UpstreamAsync(TempRepo repo, string branch)
    {
        var result = await repo.TryGitAsync("rev-parse", "--abbrev-ref", $"{branch}@{{upstream}}");
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private static async Task<bool> ExistsAsync(TempRepo repo, string name) =>
        (await repo.TryGitAsync("rev-parse", "--verify", "--quiet", $"refs/heads/{name}")).ExitCode == 0;

    // origin has feature/limits (README changed there); the local repository only knows it as origin/feature/limits.
    private static async Task<(TempRepo Local, TempRepo Origin)> WithRemoteBranchAsync()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        await local.GitAsync("switch", "-q", "-c", "feature/limits");
        local.Write("README.md", "limits\n");
        await local.GitAsync("commit", "-q", "-a", "-m", "limits");
        await local.GitAsync("push", "-q", "origin", "feature/limits");
        await local.GitAsync("switch", "-q", "main");
        await local.GitAsync("branch", "-q", "-D", "feature/limits");
        return (local, origin);
    }

    [Fact]
    public async Task A_remote_branch_becomes_a_local_branch_that_tracks_it()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Created feature/limits from origin/feature/limits and switched to it", outcome.Message);
        Assert.Equal("feature/limits", await HeadAsync(local));
        Assert.Equal("origin/feature/limits", await UpstreamAsync(local, "feature/limits"));
        Assert.Equal("limits\n", local.Read("README.md"));
        Assert.Equal("feature/limits", stack.Sessions.Current!.Status.Branch.Head);
    }

    [Fact]
    public async Task Local_changes_come_along_when_they_do_not_conflict()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        local.Write("notes.txt", "mine\n");
        await local.GitAsync("add", "notes.txt");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.EndsWith(" · your 1 change came with you", outcome.Message);
        Assert.Equal("mine\n", local.Read("notes.txt"));
    }

    [Fact]
    public async Task Changes_that_would_be_overwritten_refuse_and_create_nothing()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        local.Write("README.md", "my precious local edit\n");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.False(outcome.IsSuccess);
        Assert.Contains("nothing was changed", outcome.Message);
        Assert.Equal("main", await HeadAsync(local));
        Assert.False(await ExistsAsync(local, "feature/limits"));
        Assert.Equal("my precious local edit\n", local.Read("README.md"));
    }

    [Fact]
    public async Task A_local_branch_that_already_tracks_it_is_switched_to_instead()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("branch", "-q", "--track", "limits", "origin/feature/limits");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Switched to limits", outcome.Message);
        Assert.Equal("limits", await HeadAsync(local));
        Assert.False(await ExistsAsync(local, "feature/limits"));
    }

    [Fact]
    public async Task A_taken_name_is_refused_and_the_existing_branch_is_untouched()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("branch", "-q", "feature/limits");
        var tip = (await local.GitAsync("rev-parse", "feature/limits")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("already exists", outcome.Message);
        Assert.Equal("main", await HeadAsync(local));
        Assert.Equal(tip, (await local.GitAsync("rev-parse", "feature/limits")).Trim());
        Assert.Null(await UpstreamAsync(local, "feature/limits"));
    }

    [Fact]
    public async Task Another_name_can_be_chosen_when_the_name_is_taken()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("branch", "-q", "feature/limits");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits-origin");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("feature/limits-origin", await HeadAsync(local));
        Assert.Equal("origin/feature/limits", await UpstreamAsync(local, "feature/limits-origin"));
    }

    [Fact]
    public async Task A_pruned_remote_branch_is_refused()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        await local.GitAsync("push", "-q", "origin", "--delete", "feature/limits");

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("origin/feature/limits no longer exists. Fetch to update the remote branches.", outcome.Message);
        Assert.False(await ExistsAsync(local, "feature/limits"));
    }

    [Fact]
    public async Task A_merge_in_progress_is_refused()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("switch", "-q", "-c", "topic");
        local.Write("README.md", "topic side\n");
        await local.GitAsync("commit", "-q", "-a", "-m", "topic");
        await local.GitAsync("switch", "-q", "main");
        local.Write("README.md", "main side\n");
        await local.GitAsync("commit", "-q", "-a", "-m", "main");
        await local.TryGitAsync("merge", "topic");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.False(await ExistsAsync(local, "feature/limits"));
    }

    [Fact]
    public async Task It_works_from_a_repository_with_no_commits()
    {
        var (seed, origin) = await WithRemoteBranchAsync();
        using var _ = seed;
        using var __ = origin;
        using var empty = await TempRepo.CreateAsync();
        await empty.GitAsync("remote", "add", "origin", origin.Root);
        await empty.GitAsync("fetch", "-q", "origin");
        var stack = new RealStack();
        await stack.OpenAsync(empty.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("feature/limits", await HeadAsync(empty));
        Assert.Equal("origin/feature/limits", await UpstreamAsync(empty, "feature/limits"));
    }

    [Fact]
    public async Task A_remote_with_a_slash_in_its_name_is_split_correctly()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("remote", "add", "team/upstream", origin.Root);
        await local.GitAsync("fetch", "-q", "team/upstream");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var branches = await new GitGui.Infrastructure.Git.GitBranchService(new GitGui.Infrastructure.Git.GitProcessRunner())
            .ListAsync(local.Root, local.Executable);
        var remote = Assert.Single(branches, branch => branch.Name == "team/upstream/feature/limits");
        Assert.Equal("team/upstream", remote.Remote);
        Assert.Equal("feature/limits", remote.ShortName);

        var outcome = await CheckOutAsync(stack, "team/upstream/feature/limits", remote.ShortName);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("team/upstream/feature/limits", await UpstreamAsync(local, "feature/limits"));
    }

    [Fact]
    public async Task A_local_branch_named_like_the_remote_one_is_not_mistaken_for_it()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("branch", "-q", "origin/feature/limits", "main"); // legal, and Git prefers refs/heads when resolving
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "feature/limits");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("limits\n", local.Read("README.md"));
        Assert.Equal("origin", (await local.GitAsync("config", "branch.feature/limits.remote")).Trim());
        Assert.Equal("refs/heads/feature/limits", (await local.GitAsync("config", "branch.feature/limits.merge")).Trim());
        Assert.Equal((await local.GitAsync("rev-parse", "refs/remotes/origin/feature/limits")).Trim(), (await local.GitAsync("rev-parse", "HEAD")).Trim());
    }

    [Fact]
    public async Task An_option_looking_name_is_never_passed_to_git()
    {
        var (local, origin) = await WithRemoteBranchAsync();
        using var _ = local;
        using var __ = origin;
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await CheckOutAsync(stack, "origin/feature/limits", "--detach");

        Assert.False(outcome.IsSuccess);
        Assert.Equal("main", await HeadAsync(local));
    }
}
