using GitGui.Application.History;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class HistoryWorkflowTests
{
    private readonly Harness _h = new();

    private static GitCommitSummary Commit(string id, string subject) =>
        new(id, subject, "Test", DateTimeOffset.UnixEpoch, []);

    private async Task<HistoryScope> OpenWithHistoryAsync(int commits = 3)
    {
        for (var i = commits; i >= 1; i--)
        {
            _h.Git.Log.Add(Commit($"c{i}aaaaaaaa", $"commit {i}"));
        }

        _h.Git.AddRepository(Harness.RepoA, WithHead("c3aaaaaaaa"));
        await _h.Sessions.OpenAsync(Harness.RepoA);
        return _h.History.CurrentScope!;
    }

    private static GitRepositoryStatus WithHead(string headId, params GitFileStatus[] files)
    {
        var status = Harness.Status(files);
        return status with { Branch = status.Branch with { HeadId = headId } };
    }

    [Fact]
    public async Task A_page_loads_for_the_open_repository()
    {
        var scope = await OpenWithHistoryAsync();

        var result = await _h.History.LoadPageAsync(new HistoryPageRequest(scope, 0, 2));

        Assert.Equal(HistoryStatus.Loaded, result.Status);
        Assert.Equal(["commit 3", "commit 2"], result.Value!.Select(c => c.Subject));
        Assert.Equal((0, 2), Assert.Single(_h.Git.LogCalls));
    }

    [Fact]
    public async Task No_open_repository_means_the_request_is_obsolete_and_git_is_not_run()
    {
        var result = await _h.History.LoadPageAsync(new HistoryPageRequest(new HistoryScope(Guid.NewGuid(), "x"), 0, 10));

        Assert.Equal(HistoryStatus.Obsolete, result.Status);
        Assert.Empty(_h.Git.LogCalls);
    }

    [Fact]
    public async Task File_edits_do_not_invalidate_history_but_a_new_commit_does()
    {
        var scope = await OpenWithHistoryAsync();

        _h.Git.Statuses[Harness.RepoA] = WithHead("c3aaaaaaaa", Harness.Modified("a.txt"));
        await _h.Sessions.RefreshAsync();
        var afterEdit = await _h.History.LoadPageAsync(new HistoryPageRequest(scope, 0, 10));

        _h.Git.Statuses[Harness.RepoA] = WithHead("c4bbbbbbbb");
        await _h.Sessions.RefreshAsync();
        var afterCommit = await _h.History.LoadPageAsync(new HistoryPageRequest(scope, 0, 10));

        Assert.Equal(HistoryStatus.Loaded, afterEdit.Status);
        Assert.Equal(HistoryStatus.Obsolete, afterCommit.Status);
    }

    [Fact]
    public async Task A_result_that_arrives_after_the_repository_changed_is_discarded()
    {
        var scope = await OpenWithHistoryAsync();
        _h.Git.AddRepository(Harness.RepoB, WithHead("zzzzzzzz"));
        _h.Git.HistoryHook = async _ => await _h.Sessions.OpenAsync(Harness.RepoB);

        var result = await _h.History.LoadPageAsync(new HistoryPageRequest(scope, 0, 10));

        Assert.Equal(HistoryStatus.Obsolete, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Reads_do_not_wait_for_or_block_a_running_operation()
    {
        var scope = await OpenWithHistoryAsync();

        using (_h.Coordinator.TryBegin("long running write"))
        {
            var result = await _h.History.LoadPageAsync(new HistoryPageRequest(scope, 0, 10));
            Assert.Equal(HistoryStatus.Loaded, result.Status);
        }

        Assert.NotNull(_h.Coordinator.TryBegin("next"));
    }

    [Fact]
    public async Task Cancellation_surfaces_as_cancellation_not_as_a_failure()
    {
        var scope = await OpenWithHistoryAsync();
        using var source = new CancellationTokenSource();
        _h.Git.HistoryHook = token =>
        {
            source.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _h.History.LoadPageAsync(new HistoryPageRequest(scope, 0, 10), source.Token));
    }

    [Fact]
    public async Task A_git_failure_is_reported_with_its_message()
    {
        var scope = await OpenWithHistoryAsync();
        _h.Git.HistoryFailure = new InvalidOperationException("Unable to read the history.");

        var result = await _h.History.LoadPageAsync(new HistoryPageRequest(scope, 0, 10));

        Assert.Equal(HistoryStatus.Failed, result.Status);
        Assert.Contains("Unable to read the history", result.Message);
    }

    [Fact]
    public async Task Details_and_file_diffs_load_through_the_same_scope_check()
    {
        var scope = await OpenWithHistoryAsync();
        var file = new GitCommitFile("a.txt", null, GitFileState.Modified);
        _h.Git.Details["c3aaaaaaaa"] = new GitCommitDetails(Commit("c3aaaaaaaa", "commit 3"), "body", [file]);

        var details = await _h.History.LoadDetailsAsync(new CommitDetailsRequest(scope, "c3aaaaaaaa"));
        var diff = await _h.History.LoadFileDiffAsync(new CommitFileRequest(scope, "c3aaaaaaaa", file));

        Assert.Equal("body", details.Value!.Body);
        Assert.Equal(GitDiffKind.Text, diff.Value!.Kind);

        _h.Git.Statuses[Harness.RepoA] = WithHead("moved");
        await _h.Sessions.RefreshAsync();
        Assert.Equal(HistoryStatus.Obsolete, (await _h.History.LoadFileDiffAsync(new CommitFileRequest(scope, "c3aaaaaaaa", file))).Status);
    }
}
