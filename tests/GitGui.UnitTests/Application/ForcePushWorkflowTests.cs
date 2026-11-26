using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>The command, the refusals, the plan and the stale check, over the fake.</summary>
public sealed class ForcePushWorkflowTests
{
    private const string Tracking = "refs/remotes/origin/main";
    private readonly Harness _h = new();

    private static GitRepositoryStatus Tracked(int ahead = 1, int behind = 1) =>
        Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", "origin/main", ahead, behind) };

    private async Task<ForcePushPlan> PlanAsync()
    {
        _h.Git.AddRepository(Harness.RepoA, Tracked());
        await _h.Sessions.OpenAsync(Harness.RepoA);
        _h.Git.Refs[Tracking] = "remote-tip";
        _h.Git.Overwritten.Add(new GitCommitSummary("old", "mine", "Mara", DateTimeOffset.Now, ["base"]));
        var result = await _h.ForcePush.ReadPlanAsync();
        return result.Plan ?? throw new InvalidOperationException(result.Problem);
    }

    private Task<OperationOutcome> PushAsync(ForcePushPlan plan, bool plain = false) =>
        _h.ForcePush.PushAsync(new ForcePushRequest(_h.Sessions.Current!.Session.Id, _h.Sessions.Current.Revision, plan, plain));

    [Fact]
    public void The_lease_names_the_expected_commit_and_plain_force_does_not()
    {
        var target = new GitPushTarget("origin", "feature", "feature", false);

        Assert.Equal("push --force-with-lease=refs/heads/feature:abc origin refs/heads/feature:refs/heads/feature", string.Join(' ', new GitForcePush(target, "abc").Arguments()));
        Assert.Equal("push --force origin refs/heads/feature:refs/heads/feature", string.Join(' ', new GitForcePush(target, null).Arguments()));
    }

    [Fact]
    public void Unborn_detached_and_unpublished_branches_are_refused()
    {
        var status = Tracked();
        Assert.Null(ForcePushWorkflow.Refusal(status));
        Assert.Contains("no commits yet", ForcePushWorkflow.Refusal(status with { Branch = status.Branch with { IsUnborn = true } }));
        Assert.Contains("detached", ForcePushWorkflow.Refusal(status with { Branch = status.Branch with { Head = "(detached)" } }));
        Assert.Contains("Use Push to publish it", ForcePushWorkflow.Refusal(Harness.Status()));
    }

    [Fact]
    public async Task The_plan_reads_the_lease_and_the_commits_to_replace_and_the_push_uses_them()
    {
        var plan = await PlanAsync();

        Assert.Equal(("origin/main", "remote-tip", 1), (plan.RemoteBranch, plan.ExpectedId, plan.OverwrittenCount));
        var outcome = await PushAsync(plan);

        Assert.Equal("Force-pushed main to origin/main · replaced 1 commit", outcome.Message);
        Assert.Equal("remote-tip", Assert.Single(_h.Git.ForcePushCalls).ExpectedId);
        await PushAsync(plan, plain: true);
        Assert.True(_h.Git.ForcePushCalls[1].IsPlain);
    }

    [Fact]
    public async Task A_tracking_ref_that_moved_since_the_plan_pushes_nothing()
    {
        var plan = await PlanAsync();
        _h.Git.Refs[Tracking] = "someone-else";

        var outcome = await PushAsync(plan);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("moved since you checked", outcome.Message);
        Assert.Empty(_h.Git.ForcePushCalls);
    }

    [Fact]
    public async Task An_unknown_tracking_ref_asks_for_a_fetch()
    {
        _h.Git.AddRepository(Harness.RepoA, Tracked());
        await _h.Sessions.OpenAsync(Harness.RepoA);

        var result = await _h.ForcePush.ReadPlanAsync();

        Assert.Null(result.Plan);
        Assert.Equal("origin/main is not known here yet. Fetch, then try again.", result.Problem);
    }

    [Fact]
    public async Task A_force_push_cancelled_before_writing_everything_changed_nothing_on_the_remote()
    {
        var plan = await PlanAsync();

        var outcome = await new RemoteHold(RemoteHold.Writing(33)).CancelAsync(_h, () => PushAsync(plan));

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Equal("Force push with lease was cancelled. Nothing changed on origin.", outcome.Message);
        Assert.False(outcome.SuggestsFetch);
        Assert.False(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task A_force_push_cancelled_after_writing_everything_suggests_fetch_and_passes_progress_on()
    {
        var plan = await PlanAsync();
        var recorder = new ProgressRecorder();
        var hold = new RemoteHold(RemoteHold.Writing(100));

        var outcome = await hold.CancelAsync(
            _h,
            () => _h.ForcePush.PushAsync(new ForcePushRequest(_h.Sessions.Current!.Session.Id, _h.Sessions.Current.Revision, plan, true, recorder)));

        Assert.Equal("Force push was cancelled after sending everything. It may already be on origin; Fetch to check.", outcome.Message);
        Assert.True(outcome.SuggestsFetch);
        Assert.Equal([RemoteHold.Writing(100)], recorder.Reports);
    }
}
