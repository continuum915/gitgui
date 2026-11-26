using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class PushWorkflowTests
{
    private readonly Harness _h = new();

    private async Task<RepositorySnapshot> OpenAsync(GitRepositoryBranchStatus branch)
    {
        _h.Git.AddRepository(Harness.RepoA, new GitRepositoryStatus(branch, [], false));
        return (await _h.Sessions.OpenAsync(Harness.RepoA)).Snapshot!;
    }

    private Task<OperationOutcome> PushAsync(RepositorySnapshot snapshot) =>
        _h.Push.PushAsync(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision));

    [Fact]
    public async Task Push_sends_the_branch_to_its_upstream_without_changing_tracking()
    {
        var snapshot = await OpenAsync(new("main", "origin/main", 2, 0));

        var outcome = await PushAsync(snapshot);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(new GitPushTarget("origin", "main", "main", false), Assert.Single(_h.Git.PushCalls));
        Assert.Equal("Pushed 2 commits to origin/main", outcome.Message);
    }

    [Fact]
    public async Task Push_honours_a_different_remote_branch_name_and_slashes_in_branch_names()
    {
        var snapshot = await OpenAsync(new("feature/x", "origin/release/1.0", 1, 0));

        await PushAsync(snapshot);

        Assert.Equal(new GitPushTarget("origin", "feature/x", "release/1.0", false), Assert.Single(_h.Git.PushCalls));
    }

    [Fact]
    public async Task A_remote_name_containing_a_slash_is_matched_by_the_longest_prefix()
    {
        _h.Git.Remotes.Clear();
        _h.Git.Remotes.AddRange(["team", "team/fork"]);
        var snapshot = await OpenAsync(new("main", "team/fork/main", 1, 0));

        await PushAsync(snapshot);

        Assert.Equal(new GitPushTarget("team/fork", "main", "main", false), Assert.Single(_h.Git.PushCalls));
    }

    [Fact]
    public async Task A_branch_without_an_upstream_is_published_to_origin_and_set_up_to_track()
    {
        _h.Git.Remotes.Clear();
        _h.Git.Remotes.AddRange(["backup", "origin"]);
        var snapshot = await OpenAsync(new("topic", null, 0, 0));

        var outcome = await PushAsync(snapshot);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(new GitPushTarget("origin", "topic", "topic", true), Assert.Single(_h.Git.PushCalls));
        Assert.Contains("set it as the upstream", outcome.Message);
    }

    [Fact]
    public async Task Publishing_with_one_non_origin_remote_uses_it()
    {
        _h.Git.Remotes.Clear();
        _h.Git.Remotes.Add("github");
        var snapshot = await OpenAsync(new("topic", null, 0, 0));

        await PushAsync(snapshot);

        Assert.Equal("github", Assert.Single(_h.Git.PushCalls).Remote);
    }

    public static IEnumerable<object[]> Refused() =>
    [
        [new GitRepositoryBranchStatus("main", "origin/main", 0, 0, IsUnborn: true), new string[] { "origin" }, "no commits"],
        [new GitRepositoryBranchStatus("(detached)", null, 0, 0), new string[] { "origin" }, "detached"],
        [new GitRepositoryBranchStatus("main", "origin/main", 0, 3), new string[] { "origin" }, "Nothing to push"],
        [new GitRepositoryBranchStatus("main", "origin/main", 1, 0), Array.Empty<string>(), "no remote"],
        [new GitRepositoryBranchStatus("main", null, 0, 0), new string[] { "a", "b" }, "several remotes"],
        [new GitRepositoryBranchStatus("main", "elsewhere/main", 1, 0), new string[] { "origin" }, "not a configured remote"]
    ];

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task Push_is_refused_without_running_git_when_the_target_is_unclear_or_unsafe(
        GitRepositoryBranchStatus branch, string[] remotes, string expected)
    {
        _h.Git.Remotes.Clear();
        _h.Git.Remotes.AddRange(remotes);
        var snapshot = await OpenAsync(branch);

        var outcome = await PushAsync(snapshot);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains(expected, outcome.Message);
        Assert.Empty(_h.Git.PushCalls);
    }

    [Fact]
    public async Task A_rejected_push_is_reported_as_failed_with_the_adapters_message()
    {
        var snapshot = await OpenAsync(new("main", "origin/main", 1, 0));
        _h.Git.PushFailure = new InvalidOperationException("Push failed: the remote has commits you do not have.");

        var outcome = await PushAsync(snapshot);

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Contains("remote has commits", outcome.Message);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Fact]
    public async Task A_push_cancelled_before_writing_everything_changed_nothing_on_the_remote()
    {
        var snapshot = await OpenAsync(new("main", "origin/main", 2, 0));

        var outcome = await new RemoteHold(RemoteHold.Writing(33)).CancelAsync(_h, () => PushAsync(snapshot));

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Equal("Push was cancelled. Nothing changed on origin.", outcome.Message);
        Assert.False(outcome.SuggestsFetch);
        Assert.False(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task A_push_cancelled_after_writing_everything_may_be_on_the_remote_and_suggests_fetch()
    {
        var snapshot = await OpenAsync(new("main", "origin/main", 2, 0));

        var outcome = await new RemoteHold(RemoteHold.Writing(33), RemoteHold.Writing(100), RemoteHold.ServerResolving)
            .CancelAsync(_h, () => PushAsync(snapshot));

        Assert.Equal("Push was cancelled after sending everything. It may already be on origin; Fetch to check.", outcome.Message);
        Assert.True(outcome.SuggestsFetch);
        Assert.False(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task Push_passes_git_progress_to_the_caller()
    {
        var snapshot = await OpenAsync(new("main", "origin/main", 1, 0));
        var recorder = new ProgressRecorder();
        _h.Git.RemoteHook = (progress, _) =>
        {
            progress!.Report(RemoteHold.Writing(100));
            return Task.CompletedTask;
        };

        await _h.Push.PushAsync(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision, recorder));

        Assert.Equal([RemoteHold.Writing(100)], recorder.Reports);
    }
}
