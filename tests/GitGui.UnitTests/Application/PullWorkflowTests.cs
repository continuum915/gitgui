using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class PullWorkflowTests
{
    private readonly Harness _h = new();

    private async Task<RepositorySnapshot> OpenAsync(
        GitRepositoryBranchStatus? branch = null,
        bool conflicts = false,
        GitOperationKind operation = GitOperationKind.None)
    {
        _h.Git.AddRepository(
            Harness.RepoA,
            new GitRepositoryStatus(branch ?? new("main", "origin/main", 0, 2), [], conflicts, operation));
        return (await _h.Sessions.OpenAsync(Harness.RepoA)).Snapshot!;
    }

    private Task<OperationOutcome> PullAsync(RepositorySnapshot snapshot) =>
        _h.Pull.PullAsync(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision));

    [Fact]
    public async Task Pull_fast_forwards_and_reports_the_upstream()
    {
        var snapshot = await OpenAsync();

        var outcome = await PullAsync(snapshot);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Contains("origin/main", outcome.Message);
        Assert.Equal(1, _h.Git.PullCalls);
    }

    [Fact]
    public async Task Pull_when_nothing_moved_says_already_up_to_date()
    {
        var snapshot = await OpenAsync();
        _h.Git.PullMoves = false;

        var outcome = await PullAsync(snapshot);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("main is up to date with origin", outcome.Message);
    }

    public static IEnumerable<object[]> Refused() =>
    [
        [new GitRepositoryBranchStatus("main", null, 0, 0), GitOperationKind.None, false, "no upstream"],
        [new GitRepositoryBranchStatus("main", "origin/main", 0, 0, IsUnborn: true), GitOperationKind.None, false, "no commits"],
        [new GitRepositoryBranchStatus("(detached)", null, 0, 0), GitOperationKind.None, false, "detached"],
        [new GitRepositoryBranchStatus("main", "origin/main", 0, 1), GitOperationKind.Merge, false, "in progress"],
        [new GitRepositoryBranchStatus("main", "origin/main", 0, 1), GitOperationKind.None, true, "conflicts"]
    ];

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task Pull_is_refused_in_unsupported_states_without_running_git(
        GitRepositoryBranchStatus branch, GitOperationKind operation, bool conflicts, string expected)
    {
        var snapshot = await OpenAsync(branch, conflicts, operation);

        var outcome = await PullAsync(snapshot);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains(expected, outcome.Message);
        Assert.Equal(0, _h.Git.PullCalls);
    }

    [Fact]
    public async Task A_failed_pull_is_reported_and_the_status_is_refreshed()
    {
        var snapshot = await OpenAsync();
        _h.Git.PullFailure = new InvalidOperationException("Pull failed: diverged.");

        var outcome = await PullAsync(snapshot);

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Contains("diverged", outcome.Message);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Fact]
    public async Task Pull_with_outdated_status_is_rejected_before_touching_the_remote()
    {
        var snapshot = await OpenAsync();
        _h.Sessions.MarkStale();

        var outcome = await PullAsync(snapshot);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal(0, _h.Git.PullCalls);
    }

    [Fact]
    public async Task A_pull_cancelled_while_fetching_did_not_change_files_and_re_reads_status()
    {
        var snapshot = await OpenAsync();

        var outcome = await new RemoteHold(RemoteHold.Receiving).CancelAsync(_h, () => PullAsync(snapshot));

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Equal("Pull was cancelled before it changed your files.", outcome.Message);
        Assert.Null(outcome.Details);
        Assert.False(outcome.SuggestsFetch);
        Assert.False(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task A_pull_stopped_while_updating_files_says_so_and_explains_how_to_finish_in_details()
    {
        var snapshot = await OpenAsync();

        var outcome = await new RemoteHold(RemoteHold.Receiving, RemoteHold.UpdatingFiles).CancelAsync(_h, () => PullAsync(snapshot));

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Equal("Pull was stopped while updating your files. Some files were written; see Details for how to finish.", outcome.Message);
        Assert.Equal(RemoteCancels.PullRecovery, outcome.Details);
        Assert.Contains("index.lock", outcome.Details);
        Assert.False(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task Pull_passes_git_progress_to_the_caller()
    {
        var snapshot = await OpenAsync();
        var recorder = new ProgressRecorder();
        _h.Git.RemoteHook = (progress, _) =>
        {
            progress!.Report(RemoteHold.UpdatingFiles);
            return Task.CompletedTask;
        };

        await _h.Pull.PullAsync(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision, recorder));

        Assert.Equal([RemoteHold.UpdatingFiles], recorder.Reports);
    }
}
