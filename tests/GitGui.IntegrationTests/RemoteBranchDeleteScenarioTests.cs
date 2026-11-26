using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Delete on origin… against a bare remote on disk, through the real stack.</summary>
public sealed class RemoteBranchDeleteScenarioTests : IDisposable
{
    private readonly List<TempRepo> _repos = [];

    public void Dispose() => _repos.ForEach(repo => repo.Dispose());

    private static async Task CommitAsync(TempRepo repo, string path, string content, string message)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", "--", path);
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    /// <summary>origin has feature/old-banner with two commits nobody else has; the local branch is gone, only origin/feature/old-banner is left.</summary>
    private async Task<(TempRepo Local, TempRepo Origin, RealStack Stack)> RemoteOnlyAsync(bool keepLocal = false)
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.AddRange([local, origin]);
        await local.GitAsync("switch", "-q", "-c", "feature/old-banner");
        await CommitAsync(local, "banner.txt", "old banner\n", "Old banner");
        await CommitAsync(local, "banner.txt", "old banner, tweaked\n", "Tweak the old banner");
        await local.GitAsync("push", "-q", "-u", "origin", "feature/old-banner");
        await local.GitAsync("switch", "-q", "main");
        if (!keepLocal)
        {
            await local.GitAsync("branch", "-q", "-D", "feature/old-banner");
        }

        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        return (local, origin, stack);
    }

    private static async Task<GitBranch> RemoteBranchAsync(RealStack stack, string fullName)
    {
        var snapshot = stack.Sessions.Current!;
        var branches = await new GitGui.Infrastructure.Git.GitBranchService(new GitGui.Infrastructure.Git.GitProcessRunner()).ListAsync(snapshot.Session.Root, snapshot.Session.Executable);
        return branches.Single(branch => branch.IsRemote && branch.Name == fullName);
    }

    private static RemoteBranchDeleteRequest Request(RealStack stack, GitBranch branch, IProgress<GitProgress>? progress = null) =>
        new(stack.Sessions.Current!.Session.Id, stack.Sessions.Current.Revision, branch.Remote!, branch.ShortName, branch.TipId) { Progress = progress };

    private static async Task<bool> HasRefAsync(TempRepo repo, string refName) =>
        (await repo.TryGitAsync("rev-parse", "--verify", "--quiet", refName)).ExitCode == 0;

    [Fact]
    public async Task Delete_on_origin_removes_the_remote_branch_and_the_remote_tracking_ref_and_the_toast_command_restores_it()
    {
        var (local, origin, stack) = await RemoteOnlyAsync();
        var branch = await RemoteBranchAsync(stack, "origin/feature/old-banner");

        var read = await stack.RemoteBranchDeletes.LoadAsync(stack.Sessions.Current!, branch);
        Assert.Null(read.Problem);
        Assert.Equal(2, read.Loss!.Count);
        Assert.Equal(["Tweak the old banner", "Old banner"], read.Loss.Sample.Select(commit => commit.Subject));
        Assert.False(read.IsDefault);
        Assert.Empty(read.TrackedBy);

        var progress = new ProgressRecorder();
        var result = await stack.RemoteBranchDeletes.DeleteAsync(Request(stack, branch, progress));

        Assert.Equal(OperationStatus.Succeeded, result.Outcome.Status);
        Assert.Equal("Delete on origin", result.Outcome.Operation);
        Assert.False(await HasRefAsync(origin, "refs/heads/feature/old-banner"));
        Assert.False(await HasRefAsync(local, "refs/remotes/origin/feature/old-banner"));
        Assert.Contains($"git push origin {branch.TipId}:refs/heads/feature/old-banner", result.Outcome.Message);

        await local.GitAsync("push", "-q", "origin", $"{branch.TipId}:refs/heads/feature/old-banner");
        Assert.Equal(branch.TipId, (await origin.GitAsync("rev-parse", "refs/heads/feature/old-banner")).Trim());
    }

    [Fact]
    public async Task A_local_branch_that_tracks_it_stays_and_is_named()
    {
        var (local, origin, stack) = await RemoteOnlyAsync(keepLocal: true);
        var branch = await RemoteBranchAsync(stack, "origin/feature/old-banner");

        var read = await stack.RemoteBranchDeletes.LoadAsync(stack.Sessions.Current!, branch);
        Assert.Equal(0, read.Loss!.Count); // the local branch has the same commits
        Assert.Equal(["feature/old-banner"], read.TrackedBy.Select(tracked => tracked.Name));

        var result = await stack.RemoteBranchDeletes.DeleteAsync(Request(stack, branch));

        Assert.True(result.Outcome.IsSuccess);
        Assert.Equal(["feature/old-banner"], result.TrackedBy.Select(tracked => tracked.Name));
        Assert.Contains("The local feature/old-banner still tracks it.", result.Outcome.Message);
        Assert.True(await HasRefAsync(local, "refs/heads/feature/old-banner"));
        Assert.Equal("refs/heads/feature/old-banner", (await local.GitAsync("config", "branch.feature/old-banner.merge")).Trim());
        Assert.False(await HasRefAsync(origin, "refs/heads/feature/old-banner"));
    }

    [Fact]
    public async Task A_push_by_another_clone_after_the_fetch_makes_the_lease_refuse_and_nothing_is_deleted()
    {
        var (_, origin, stack) = await RemoteOnlyAsync();
        var branch = await RemoteBranchAsync(stack, "origin/feature/old-banner");
        var other = await TempRepo.CloneAsync(origin);
        _repos.Add(other);
        await other.GitAsync("switch", "-q", "feature/old-banner");
        await CommitAsync(other, "banner.txt", "their banner\n", "Their banner");
        await other.GitAsync("push", "-q", "origin", "feature/old-banner");
        var theirs = (await other.GitAsync("rev-parse", "HEAD")).Trim();

        var result = await stack.RemoteBranchDeletes.DeleteAsync(Request(stack, branch));

        Assert.Equal(OperationStatus.Rejected, result.Outcome.Status);
        Assert.True(result.Stale);
        Assert.Equal("Someone pushed to origin/feature/old-banner since the last fetch, so it was not deleted. Fetch to see the new commits, then decide again.", result.Outcome.Message);
        Assert.Contains("stale info", result.Outcome.Details);
        Assert.Equal(theirs, (await origin.GitAsync("rev-parse", "refs/heads/feature/old-banner")).Trim());
    }

    [Fact]
    public async Task Cancelling_while_a_pre_receive_hook_holds_the_push_leaves_the_branch_on_the_remote()
    {
        var (local, origin, stack) = await RemoteOnlyAsync();
        var branch = await RemoteBranchAsync(stack, "origin/feature/old-banner");
        RemoteProgress.HoldingHook(origin, "pre-receive", "Checking policy...");
        using var cancel = new CancellationTokenSource();
        var progress = new ProgressRecorder(report =>
        {
            if (report is { Remote: true, Phase: "Checking policy…" })
            {
                cancel.Cancel();
            }
        });

        var result = await stack.RemoteBranchDeletes.DeleteAsync(Request(stack, branch, progress), cancel.Token);

        Assert.Equal(OperationStatus.Cancelled, result.Outcome.Status);
        Assert.True(result.Outcome.SuggestsFetch);
        Assert.Equal("Delete on origin was cancelled. origin may or may not have deleted feature/old-banner yet; Fetch to check.", result.Outcome.Message);
        Assert.Contains(progress.Reports, report => report is { Remote: true, RemoteName: "origin" });
        Assert.Equal(branch.TipId, (await origin.GitAsync("rev-parse", "refs/heads/feature/old-banner")).Trim());
        Assert.True(await HasRefAsync(local, "refs/remotes/origin/feature/old-banner"));
        Assert.False(stack.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task The_default_branch_flag_follows_the_remotes_HEAD_and_otherwise_main_or_master()
    {
        var (local, _, stack) = await RemoteOnlyAsync();
        var main = await RemoteBranchAsync(stack, "origin/main");
        var banner = await RemoteBranchAsync(stack, "origin/feature/old-banner");

        // CreateWithOriginAsync adds the remote by hand, so origin/HEAD is not set: main is taken to be the default.
        Assert.True((await stack.RemoteBranchDeletes.LoadAsync(stack.Sessions.Current!, main)).IsDefault);
        Assert.False((await stack.RemoteBranchDeletes.LoadAsync(stack.Sessions.Current!, banner)).IsDefault);

        await local.GitAsync("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/feature/old-banner");
        var read = await stack.RemoteBranchDeletes.LoadAsync(stack.Sessions.Current!, banner);
        Assert.True(read.IsDefault);
        Assert.Equal(2, read.Loss!.Count); // origin/HEAD points at it, but is not another branch
        Assert.False((await stack.RemoteBranchDeletes.LoadAsync(stack.Sessions.Current!, main)).IsDefault);
    }

    [Fact]
    public async Task A_remote_tracking_branch_moved_by_a_fetch_or_a_removed_remote_is_refused_before_Git_runs()
    {
        var (local, origin, stack) = await RemoteOnlyAsync();
        var branch = await RemoteBranchAsync(stack, "origin/feature/old-banner");
        var other = await TempRepo.CloneAsync(origin);
        _repos.Add(other);
        await other.GitAsync("switch", "-q", "feature/old-banner");
        await CommitAsync(other, "banner.txt", "their banner\n", "Their banner");
        await other.GitAsync("push", "-q", "origin", "feature/old-banner");
        await local.GitAsync("fetch", "-q");

        var moved = await stack.RemoteBranchDeletes.DeleteAsync(Request(stack, branch));
        Assert.Equal(OperationStatus.Rejected, moved.Outcome.Status);
        Assert.False(moved.Stale);
        Assert.StartsWith("origin/feature/old-banner moved since you opened the dialog", moved.Outcome.Message);

        await local.GitAsync("remote", "remove", "origin");
        await stack.Sessions.RefreshAsync(); // main's upstream went with the remote
        var gone = await stack.RemoteBranchDeletes.DeleteAsync(Request(stack, branch));
        Assert.Equal("The remote origin is no longer configured here, so nothing was deleted.", gone.Outcome.Message);
        Assert.True(await HasRefAsync(origin, "refs/heads/feature/old-banner"));
    }

    [Fact]
    public async Task Option_looking_names_never_reach_Git()
    {
        var (local, _, _) = await RemoteOnlyAsync();
        var tip = (await local.GitAsync("rev-parse", "main")).Trim();

        await Assert.ThrowsAsync<ArgumentException>(() => RemoteProgress.Service.DeleteRemoteBranchAsync(local.Root, "--upload-pack=x", "main", tip, null, local.Executable));
        await Assert.ThrowsAsync<ArgumentException>(() => RemoteProgress.Service.DeleteRemoteBranchAsync(local.Root, "origin", "-x", tip, null, local.Executable));
        await Assert.ThrowsAsync<ArgumentException>(() => RemoteProgress.Service.DeleteRemoteBranchAsync(local.Root, "origin", "main", "HEAD", null, local.Executable));
    }
}
