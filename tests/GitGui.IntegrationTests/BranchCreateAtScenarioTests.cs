using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Creating a branch at a History commit through the real stack over real Git.</summary>
public sealed class BranchCreateAtScenarioTests
{
    private sealed record Setup(TempRepo Local, TempRepo Origin, RealStack Stack, string First, string Second) : IDisposable
    {
        public void Dispose()
        {
            Local.Dispose();
            Origin.Dispose();
        }
    }

    // origin has main and feature at the first commit, tagged v1; local main has a second commit that adds a.txt.
    private static async Task<Setup> SetUpAsync()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        var first = (await local.GitAsync("rev-parse", "HEAD")).Trim();
        await local.GitAsync("tag", "v1");
        await local.GitAsync("push", "-q", "origin", "main:feature");
        await local.GitAsync("fetch", "-q", "origin");
        local.Write("a.txt", "second\n");
        await local.GitAsync("add", "a.txt");
        await local.GitAsync("commit", "-q", "-m", "second");
        var second = (await local.GitAsync("rev-parse", "HEAD")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        return new Setup(local, origin, stack, first, second);
    }

    private static Task<OperationOutcome> CreateAsync(RealStack stack, string name, string commitId, BranchStart start, bool track = false, bool switchToIt = false)
    {
        var current = stack.Sessions.Current!;
        return stack.BranchCreateAts.CreateAtAsync(new CreateBranchAtRequest(current.Session.Id, current.Revision, name, commitId, start) { Track = track, SwitchToIt = switchToIt });
    }

    private static async Task<string?> ConfigAsync(TempRepo repo, string key)
    {
        var result = await repo.TryGitAsync("config", key);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private static async Task<string?> TipAsync(TempRepo repo, string branch)
    {
        var result = await repo.TryGitAsync("rev-parse", "--verify", "--quiet", "refs/heads/" + branch);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    [Fact]
    public async Task A_branch_is_created_at_an_older_commit_without_switching()
    {
        using var setup = await SetUpAsync();

        var outcome = await CreateAsync(setup.Stack, "old", setup.First, BranchStart.Commit(setup.First));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal($"Created old at {setup.First[..8]}. You are still on main.", outcome.Message);
        Assert.Equal(setup.First, await TipAsync(setup.Local, "old"));
        Assert.Equal("main", setup.Stack.Sessions.Current!.Status.Branch.Head);
        Assert.Null(await ConfigAsync(setup.Local, "branch.old.remote"));
    }

    [Fact]
    public async Task A_tag_start_never_tracks()
    {
        using var setup = await SetUpAsync();

        var outcome = await CreateAsync(setup.Stack, "from-tag", setup.First, BranchStart.Tag("v1"), track: true);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(setup.First, await TipAsync(setup.Local, "from-tag"));
        Assert.Null(await ConfigAsync(setup.Local, "branch.from-tag.remote"));
    }

    [Fact]
    public async Task A_remote_start_tracks_with_Track_and_no_track_beats_autoSetupMerge_without_it()
    {
        using var setup = await SetUpAsync();
        await setup.Local.GitAsync("config", "branch.autoSetupMerge", "always");

        var tracked = await CreateAsync(setup.Stack, "feature", setup.First, BranchStart.Remote("origin/feature"), track: true);
        var untracked = await CreateAsync(setup.Stack, "copy", setup.First, BranchStart.Remote("origin/feature"));

        Assert.True(tracked.IsSuccess, tracked.Message);
        Assert.Equal("origin", await ConfigAsync(setup.Local, "branch.feature.remote"));
        Assert.Equal("refs/heads/feature", await ConfigAsync(setup.Local, "branch.feature.merge"));
        Assert.True(untracked.IsSuccess, untracked.Message);
        Assert.Equal(setup.First, await TipAsync(setup.Local, "copy"));
        Assert.Null(await ConfigAsync(setup.Local, "branch.copy.remote"));
        Assert.Null(await ConfigAsync(setup.Local, "branch.copy.merge"));
    }

    [Fact]
    public async Task Switching_carries_a_local_change_along()
    {
        using var setup = await SetUpAsync();
        setup.Local.Write("README.md", "# readme, edited\n");
        await setup.Stack.Sessions.RefreshAsync();

        var outcome = await CreateAsync(setup.Stack, "back", setup.First, BranchStart.Remote("origin/feature"), track: true, switchToIt: true);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal($"Created back at {setup.First[..8]} and switched to it · your 1 change came with you", outcome.Message);
        var status = setup.Stack.Sessions.Current!.Status;
        Assert.Equal("back", status.Branch.Head);
        Assert.Equal("origin/feature", status.Branch.Upstream);
        Assert.Equal("# readme, edited\n", setup.Local.Read("README.md"));
    }

    [Fact]
    public async Task Switching_with_a_conflicting_change_is_refused_and_creates_nothing()
    {
        using var setup = await SetUpAsync();
        setup.Local.Write("a.txt", "changed here\n");
        await setup.Stack.Sessions.RefreshAsync();

        var outcome = await CreateAsync(setup.Stack, "back", setup.First, BranchStart.Commit(setup.First), switchToIt: true);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.StartsWith("Git did not create 'back'", outcome.Message);
        Assert.Contains("a.txt", outcome.Details);
        Assert.Null(await TipAsync(setup.Local, "back"));
        Assert.Equal("main", setup.Stack.Sessions.Current!.Status.Branch.Head);
        Assert.Equal("changed here\n", setup.Local.Read("a.txt"));
    }

    [Fact]
    public async Task A_detached_commit_is_saved_on_a_new_branch()
    {
        using var setup = await SetUpAsync();
        await setup.Local.GitAsync("switch", "-q", "--detach", setup.Second);
        await setup.Stack.Sessions.RefreshAsync();
        Assert.True(setup.Stack.Sessions.Current!.Status.Branch.IsDetached);

        var outcome = await CreateAsync(setup.Stack, "rescue", setup.Second, BranchStart.Commit(setup.Second), switchToIt: true);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("rescue", setup.Stack.Sessions.Current!.Status.Branch.Head);
        Assert.Equal(setup.Second, await TipAsync(setup.Local, "rescue"));
    }

    [Fact]
    public async Task A_deleted_tag_start_and_a_taken_name_are_refused_up_front()
    {
        using var setup = await SetUpAsync();
        await setup.Local.GitAsync("tag", "-d", "v1");

        var gone = await CreateAsync(setup.Stack, "from-tag", setup.First, BranchStart.Tag("v1"));
        var taken = await CreateAsync(setup.Stack, "main", setup.First, BranchStart.Commit(setup.First));
        var moved = await CreateAsync(setup.Stack, "y", setup.Second, BranchStart.Remote("origin/feature"));

        Assert.Equal(OperationStatus.Rejected, gone.Status);
        Assert.Equal($"The tag v1 no longer exists. Start at {setup.First[..8]} itself instead; nothing was created.", gone.Message);
        Assert.Equal(BranchRefusals.Taken("main"), taken.Message);
        Assert.Contains("no longer points at", moved.Message);
        Assert.Null(await TipAsync(setup.Local, "from-tag"));
        Assert.Null(await TipAsync(setup.Local, "y"));
    }

    [Fact]
    public async Task Option_looking_names_and_starts_never_reach_Git()
    {
        using var setup = await SetUpAsync();
        var service = new GitGui.Infrastructure.Git.GitBranchChangeService(new GitGui.Infrastructure.Git.GitProcessRunner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAtAsync(setup.Local.Root, "--force", BranchStart.Commit(setup.First), false, false, setup.Local.Executable));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAtAsync(setup.Local.Root, "y", new BranchStart("--orphan", "x", false), false, false, setup.Local.Executable));
        Assert.Null(await TipAsync(setup.Local, "y"));
    }
}
