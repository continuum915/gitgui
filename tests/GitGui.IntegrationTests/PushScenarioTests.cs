using GitGui.Domain.Git;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Push and publish through the real stack against a local bare remote.</summary>
public sealed class PushScenarioTests
{
    private static async Task<OperationOutcome> PushAsync(RealStack stack)
    {
        var current = stack.Sessions.Current!;
        return await stack.Push.PushAsync(new RemoteActionRequest(current.Session.Id, current.Revision));
    }

    private static async Task CommitFileAsync(TempRepo repo, string file, string content)
    {
        repo.Write(file, content);
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", $"change {file}");
    }

    [Fact]
    public async Task Push_sends_new_commits_and_the_ahead_count_returns_to_zero()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await CommitFileAsync(local, "new.txt", "new\n");
        var stack = new RealStack();
        var before = await stack.OpenAsync(local.Root);
        Assert.Equal(1, before.Status.Branch.AheadBy);

        var outcome = await PushAsync(stack);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(0, stack.Sessions.Current!.Status.Branch.AheadBy);
        Assert.Equal(
            (await local.GitAsync("rev-parse", "HEAD")).Trim(),
            (await origin.GitAsync("rev-parse", "refs/heads/main")).Trim());
    }

    [Fact]
    public async Task Publishing_a_new_branch_creates_it_on_the_remote_and_sets_the_upstream()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await local.GitAsync("switch", "-q", "-c", "feature/login");
        await CommitFileAsync(local, "login.txt", "login\n");
        var stack = new RealStack();
        var before = await stack.OpenAsync(local.Root);
        Assert.False(before.Status.Branch.HasUpstream);

        var outcome = await PushAsync(stack);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Contains("Published", outcome.Message);
        Assert.Equal("origin/feature/login", stack.Sessions.Current!.Status.Branch.Upstream);
        Assert.Equal(
            (await local.GitAsync("rev-parse", "HEAD")).Trim(),
            (await origin.GitAsync("rev-parse", "refs/heads/feature/login")).Trim());
    }

    [Fact]
    public async Task A_push_the_remote_would_reject_is_explained_and_never_forced()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using (var other = await TempRepo.CloneAsync(origin))
        {
            await CommitFileAsync(other, "theirs.txt", "theirs\n");
            await other.GitAsync("push", "-q");
        }

        await CommitFileAsync(local, "mine.txt", "mine\n");
        var remoteHead = (await origin.GitAsync("rev-parse", "refs/heads/main")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await PushAsync(stack);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("Pull, then push again", outcome.Message);
        Assert.Contains("or force push to replace them", outcome.Message);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Details));
        Assert.Equal(remoteHead, (await origin.GitAsync("rev-parse", "refs/heads/main")).Trim());
    }

    [Fact]
    public async Task A_rejecting_pre_push_hook_blocks_the_push_and_shows_its_output()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await CommitFileAsync(local, "new.txt", "new\n");
        File.WriteAllText(
            Path.Combine(local.Root, ".git", "hooks", "pre-push"),
            "#!/bin/sh\necho 'policy: no pushing today' >&2\nexit 1\n");
        var remoteHead = (await origin.GitAsync("rev-parse", "refs/heads/main")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await PushAsync(stack);

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Contains("policy: no pushing today", outcome.Details);
        Assert.Equal(remoteHead, (await origin.GitAsync("rev-parse", "refs/heads/main")).Trim());
    }

    [Fact]
    public async Task Pushing_with_nothing_ahead_is_rejected_without_contacting_the_remote()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await PushAsync(stack);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("Nothing to push", outcome.Message);
    }

    [Fact]
    public async Task Push_works_when_the_user_has_configured_a_different_push_default()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await local.GitAsync("config", "push.default", "nothing");
        await CommitFileAsync(local, "new.txt", "new\n");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await PushAsync(stack);

        Assert.True(outcome.IsSuccess, outcome.Message);
    }

    // The service streams --progress output; a cancel ends Git and whatever the remote's hook was doing.

    private static readonly GitPushTarget MainToOrigin = new("origin", "main", "main", SetUpstream: false);

    private static async Task<string> RevAsync(TempRepo repo, string name) => (await repo.GitAsync("rev-parse", name)).Trim();

    [Fact]
    public async Task Push_reports_writing_objects_then_the_servers_resolving_deltas()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        // The remote indexes every pack (instead of unpacking small ones), so it reports "Resolving deltas" as a hosted remote does.
        await origin.GitAsync("config", "receive.unpackLimit", "1");
        await CommitFileAsync(local, "numbers.txt", string.Join('\n', Enumerable.Range(1, 20_000)) + "\n");
        await local.GitAsync("push", "-q");
        await CommitFileAsync(local, "numbers.txt", string.Join('\n', Enumerable.Range(1, 20_001)) + "\n");
        var progress = new ProgressRecorder();

        await RemoteProgress.Service.PushAsync(local.Root, MainToOrigin, progress, local.Executable);

        var writing = progress.Last(report => report is { Remote: false, Phase: "Writing objects", Percent: 100 });
        var resolving = progress.First(report => report is { Remote: true, Phase: "Resolving deltas" });
        Assert.True(writing >= 0 && writing < resolving, string.Join(" | ", progress.Reports));
        Assert.Equal("origin", progress.Reports[resolving].RemoteName);
        Assert.True(progress.Log.SentEverything);
        Assert.Equal(await RevAsync(local, "HEAD"), await RevAsync(origin, "main"));
    }

    [Fact]
    public async Task Cancelling_a_push_held_in_the_remotes_pre_receive_hook_leaves_the_remote_unchanged()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await RemoteProgress.CommitRandomFilesAsync(local);
        RemoteProgress.HoldingHook(origin, "pre-receive", "Checking policy...");
        var remoteBefore = await RevAsync(origin, "main");
        using var cancel = new CancellationTokenSource();
        var progress = new ProgressRecorder(report =>
        {
            if (report is { Remote: true, Phase: "Checking policy…" })
            {
                cancel.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RemoteProgress.Service.PushAsync(local.Root, MainToOrigin, progress, local.Executable, cancel.Token));

        Assert.Contains(progress.Reports, report => report is { Remote: true, RemoteName: "origin", Phase: "Checking policy…" });
        Assert.Equal(remoteBefore, await RevAsync(origin, "main"));
    }

    [Fact]
    public async Task Cancelling_in_the_remotes_post_receive_hook_after_writing_everything_leaves_the_remote_moved()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await RemoteProgress.CommitRandomFilesAsync(local);
        RemoteProgress.HoldingHook(origin, "post-receive", "Notifying the build server...");
        var trackingBefore = await RevAsync(local, "refs/remotes/origin/main");
        using var cancel = new CancellationTokenSource();
        var progress = new ProgressRecorder(report =>
        {
            if (report is { Remote: true, Phase: "Notifying the build server…" })
            {
                cancel.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RemoteProgress.Service.PushAsync(local.Root, MainToOrigin, progress, local.Executable, cancel.Token));

        Assert.True(progress.Log.SentEverything);
        Assert.Equal(await RevAsync(local, "HEAD"), await RevAsync(origin, "main"));
        Assert.Equal(trackingBefore, await RevAsync(local, "refs/remotes/origin/main")); // the probe's "ahead 1"
    }
}
