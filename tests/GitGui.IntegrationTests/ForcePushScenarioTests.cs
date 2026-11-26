using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Lease and plain force against a bare remote on disk, through the real stack.</summary>
public sealed class ForcePushScenarioTests : IDisposable
{
    private readonly List<TempRepo> _repos = [];

    public void Dispose() => _repos.ForEach(repo => repo.Dispose());

    private static async Task CommitAsync(TempRepo repo, string path, string content, string message)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", "--", path);
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    /// <summary>A pushed "mine" commit on main, then amended locally (so a normal push is refused).</summary>
    private async Task<(TempRepo Local, TempRepo Origin, RealStack Stack)> AmendedAsync()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.AddRange([local, origin]);
        await CommitAsync(local, "mine.txt", "mine\n", "mine");
        await local.GitAsync("push", "-q");
        await local.GitAsync("commit", "-q", "--amend", "-m", "mine, reworded");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        return (local, origin, stack);
    }

    /// <summary>Another clone pushes "theirs" on top of the remote's main.</summary>
    private async Task OtherPushesAsync(TempRepo origin)
    {
        var other = await TempRepo.CloneAsync(origin);
        _repos.Add(other);
        await CommitAsync(other, "theirs.txt", "theirs\n", "their work");
        await other.GitAsync("push", "-q", "origin", "main");
    }

    private static async Task<ForcePushPlan> PlanAsync(RealStack stack)
    {
        await stack.Sessions.RefreshAsync();
        var result = await stack.ForcePush.ReadPlanAsync();
        return result.Plan ?? throw new InvalidOperationException(result.Problem);
    }

    private static Task<OperationOutcome> PushAsync(RealStack stack, ForcePushPlan plan, bool plain = false) =>
        stack.ForcePush.PushAsync(new ForcePushRequest(stack.Sessions.Current!.Session.Id, stack.Sessions.Current.Revision, plan, plain));

    private static async Task<string> RevAsync(TempRepo repo, string name) => (await repo.GitAsync("rev-parse", name)).Trim();

    [Fact]
    public async Task After_an_amend_the_plan_lists_the_replaced_commit_and_the_lease_pushes()
    {
        var (local, origin, stack) = await AmendedAsync();
        Assert.Equal(OperationStatus.Rejected, (await stack.Push.PushAsync(new RemoteActionRequest(stack.Sessions.Current!.Session.Id, stack.Sessions.Current.Revision))).Status);

        var plan = await PlanAsync(stack);
        Assert.Equal(("origin/main", "refs/remotes/origin/main"), (plan.RemoteBranch, plan.TrackingRef));
        Assert.Equal(await RevAsync(origin, "main"), plan.ExpectedId);
        Assert.Equal("mine", Assert.Single(plan.Overwritten).Subject);

        var outcome = await PushAsync(stack, plan);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Force-pushed main to origin/main · replaced 1 commit", outcome.Message);
        Assert.Equal(await RevAsync(local, "HEAD"), await RevAsync(origin, "main"));
    }

    [Fact]
    public async Task The_lease_refuses_when_someone_pushed_after_the_last_fetch_and_plain_force_overwrites()
    {
        var (local, origin, stack) = await AmendedAsync();
        var plan = await PlanAsync(stack);
        await OtherPushesAsync(origin);
        var theirs = await RevAsync(origin, "main");

        var leased = await PushAsync(stack, plan);

        Assert.Equal(OperationStatus.Rejected, leased.Status);
        Assert.Contains("changed since you last fetched", leased.Message);
        Assert.Equal(theirs, await RevAsync(origin, "main"));

        var forced = await PushAsync(stack, await PlanAsync(stack), plain: true);
        Assert.True(forced.IsSuccess, forced.Message);
        Assert.Equal(await RevAsync(local, "HEAD"), await RevAsync(origin, "main"));
    }

    [Fact]
    public async Task After_a_fetch_the_plan_shows_their_commit_and_a_moved_tracking_ref_refuses_before_git_runs()
    {
        var (local, origin, stack) = await AmendedAsync();
        var stale = await PlanAsync(stack);
        await OtherPushesAsync(origin);
        await local.GitAsync("fetch", "-q");
        await stack.Sessions.RefreshAsync(); // the app saw the fetch, but the plan is from before it

        var moved = await PushAsync(stack, stale);
        Assert.Equal(OperationStatus.Rejected, moved.Status);
        Assert.Contains("moved since you checked", moved.Message);

        var plan = await PlanAsync(stack);
        Assert.Equal(["their work", "mine"], plan.Overwritten.Select(commit => commit.Subject));
        Assert.Equal(2, plan.OverwrittenCount);
    }

    [Fact]
    public async Task Force_if_includes_does_nothing_next_to_an_explicit_lease()
    {
        // Why: after a fetch the tracking ref has their commit, which the local branch does not include.
        // If --force-if-includes were active with an explicit lease, Git would refuse; it pushes, so it is a no-op there.
        var (local, origin, _) = await AmendedAsync();
        await OtherPushesAsync(origin);
        await local.GitAsync("fetch", "-q");
        var expected = await RevAsync(local, "refs/remotes/origin/main");

        var result = await local.TryGitAsync("push", $"--force-with-lease=refs/heads/main:{expected}", "--force-if-includes", "origin", "refs/heads/main:refs/heads/main");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(await RevAsync(local, "HEAD"), await RevAsync(origin, "main"));
    }

    [Fact]
    public async Task A_pre_push_hook_runs_and_can_stop_the_force_push()
    {
        var (local, origin, stack) = await AmendedAsync();
        var before = await RevAsync(origin, "main");
        local.Write(".git/hooks/pre-push", "#!/bin/sh\necho ran > \"$(git rev-parse --git-dir)/pre-push-ran\"\nexit 1\n");
        var plan = await PlanAsync(stack);

        var outcome = await PushAsync(stack, plan);

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.True(local.Exists(".git/pre-push-ran"));
        Assert.Equal(before, await RevAsync(origin, "main"));
    }

    [Fact]
    public async Task A_branch_without_upstream_has_no_plan()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var result = await stack.ForcePush.ReadPlanAsync();

        Assert.Null(result.Plan);
        Assert.Contains("has no upstream", result.Problem);
    }

    [Fact]
    public void The_log_parser_reads_ids_parents_author_date_and_subject()
    {
        var output = "a1\u001fp1 p2\u001fMara\u001f2026-11-17T10:00:00+01:00\u001fMerge x\0\na2\u001f\u001fJonas\u001f2026-11-16T09:00:00Z\u001fRoot\0";

        var commits = OverwrittenLog.Parse(output);

        Assert.Equal(["a1", "a2"], commits.Select(commit => commit.Id));
        Assert.True(commits[0].IsMerge);
        Assert.True(commits[1].IsRoot);
        Assert.Equal(("Mara", "Merge x"), (commits[0].AuthorName, commits[0].Subject));
    }

    [Fact]
    public async Task A_force_push_reports_its_progress_and_replaces_the_remote_branch()
    {
        var (local, origin, _) = await AmendedAsync();
        await RemoteProgress.CommitRandomFilesAsync(local);
        var push = new GitForcePush(new GitPushTarget("origin", "main", "main", SetUpstream: false), await RevAsync(origin, "main"));
        var progress = new ProgressRecorder();

        await RemoteProgress.Service.ForcePushAsync(local.Root, push, progress, local.Executable);

        var counting = progress.First(report => report is { Remote: false, Phase: "Counting objects" });
        var writing = progress.Last(report => report is { Remote: false, Phase: "Writing objects", Percent: 100 });
        Assert.True(counting >= 0 && counting < writing, string.Join(" | ", progress.Reports));
        Assert.True(progress.Log.SentEverything);
        Assert.Equal(await RevAsync(local, "HEAD"), await RevAsync(origin, "main"));
    }
}
