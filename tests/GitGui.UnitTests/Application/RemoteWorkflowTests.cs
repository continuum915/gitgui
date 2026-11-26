using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class RemoteWorkflowTests
{
    private readonly Harness _h = new();

    private static RemoteActionRequest Request(GitGui.Application.Sessions.RepositorySnapshot snapshot) =>
        new(snapshot.Session.Id, snapshot.Revision);

    [Fact]
    public async Task Fetch_runs_git_fetch_for_the_reviewed_session()
    {
        var snapshot = await _h.OpenAAsync(Harness.Modified("a.txt"));

        var outcome = await _h.Fetch.FetchAsync(Request(snapshot));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(1, _h.Git.FetchCalls);
    }

    [Fact]
    public async Task Fetch_without_a_remote_is_rejected_with_guidance_and_runs_nothing()
    {
        var snapshot = await _h.OpenAAsync();
        _h.Git.Remotes.Clear();

        var outcome = await _h.Fetch.FetchAsync(Request(snapshot));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("no remote", outcome.Message);
        Assert.Equal(0, _h.Git.FetchCalls);
    }

    [Fact]
    public async Task Fetch_for_a_session_that_is_no_longer_active_is_rejected()
    {
        var snapshot = await _h.OpenAAsync();

        var outcome = await _h.Fetch.FetchAsync(new RemoteActionRequest(Guid.NewGuid(), snapshot.Revision));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal(0, _h.Git.FetchCalls);
    }

    [Fact]
    public async Task A_failed_fetch_reports_the_failure_and_leaves_the_app_usable()
    {
        var snapshot = await _h.OpenAAsync();
        _h.Git.FetchFailure = new InvalidOperationException("Fetch failed: no route.");

        var outcome = await _h.Fetch.FetchAsync(Request(snapshot));

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Contains("no route", outcome.Message);
        Assert.False(_h.Coordinator.IsBusy);
        Assert.False(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task A_cancelled_fetch_says_what_is_unchanged_re_reads_status_and_suggests_fetch()
    {
        var snapshot = await _h.OpenAAsync();
        var statusReads = _h.Git.StatusCalls.Count;

        var outcome = await new RemoteHold(RemoteHold.Receiving).CancelAsync(_h, () => _h.Fetch.FetchAsync(Request(snapshot)));

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Equal(
            "Fetch was cancelled. Your branches and files are unchanged; remote branches not yet updated will be on the next fetch.",
            outcome.Message);
        Assert.True(outcome.SuggestsFetch);
        Assert.True(_h.Git.StatusCalls.Count > statusReads + 1, "status is re-read after the cancel");
        Assert.False(outcome.Snapshot!.IsStale);
        Assert.False(_h.Sessions.Current!.IsStale);
        Assert.False(_h.Coordinator.IsBusy);

        // Writes are not blocked: the next fetch runs without a refresh.
        _h.Git.RemoteHook = null;
        var again = await _h.Fetch.FetchAsync(Request(_h.Sessions.Current));
        Assert.True(again.IsSuccess, again.Message);
    }

    [Fact]
    public async Task When_the_status_cannot_be_re_read_after_a_cancel_the_snapshot_is_stale()
    {
        var snapshot = await _h.OpenAAsync();
        var hold = new RemoteHold(RemoteHold.Receiving);
        _h.Git.RemoteHook = hold.HoldAsync;
        var running = _h.Fetch.FetchAsync(Request(snapshot));
        await Ui.UntilAsync(() => hold.Holding);
        _h.Git.StatusFailure = new InvalidOperationException("status broke");

        _h.Coordinator.CancelActive();
        var outcome = await running;

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.StartsWith("Fetch was cancelled. Your branches and files are unchanged;", outcome.Message);
        Assert.EndsWith("Refresh to see the current state.", outcome.Message);
        Assert.True(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task Closing_the_window_during_a_fetch_cancels_it_without_the_fetch_specific_account()
    {
        var snapshot = await _h.OpenAAsync();
        var hold = new RemoteHold(RemoteHold.Receiving);
        _h.Git.RemoteHook = hold.HoldAsync;
        var running = _h.Fetch.FetchAsync(Request(snapshot));
        await Ui.UntilAsync(() => hold.Holding);
        var statusReads = _h.Git.StatusCalls.Count;

        _h.Coordinator.Shutdown();
        var outcome = await running;

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Contains("may or may not have been applied", outcome.Message);
        Assert.False(outcome.SuggestsFetch);
        Assert.Equal(statusReads, _h.Git.StatusCalls.Count);
    }

    [Fact]
    public async Task Fetch_passes_git_progress_to_the_caller_through_a_tracker()
    {
        var snapshot = await _h.OpenAAsync();
        var recorder = new ProgressRecorder();
        _h.Git.RemoteHook = (progress, _) =>
        {
            progress!.Report(RemoteHold.ServerResolving);
            progress.Report(RemoteHold.Receiving);
            return Task.CompletedTask;
        };

        var outcome = await _h.Fetch.FetchAsync(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision, recorder));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.IsType<RemoteProgressTracker>(_h.Git.RemoteProgress);
        Assert.Equal([RemoteHold.ServerResolving, RemoteHold.Receiving], recorder.Reports);
    }

    [Fact]
    public async Task Remote_operations_have_no_time_limit()
    {
        Assert.Equal(Timeout.InfiniteTimeSpan, RemoteTimeouts.Network);

        // A window whose default limit is 50 ms still lets a 300 ms fetch finish.
        var coordinator = new OperationCoordinator(TimeSpan.FromMilliseconds(50));
        var sessions = new RepositorySessionService(coordinator, _h.Git, _h.Git, _h.Git);
        var fetch = new FetchWorkflow(new MutationRunner(coordinator, sessions), _h.Git);
        _h.Git.AddRepository(Harness.RepoA, Harness.Status());
        var snapshot = (await sessions.OpenAsync(Harness.RepoA)).Snapshot!;
        _h.Git.RemoteHook = (_, token) => Task.Delay(300, token);

        var outcome = await fetch.FetchAsync(Request(snapshot));

        Assert.True(outcome.IsSuccess, outcome.Message);
    }
}
