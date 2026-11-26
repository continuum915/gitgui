using GitGui.Application.FileHistory;
using GitGui.Application.History;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>The File tab's reads, their scope (session; HEAD only when the read depends on it) and failures.</summary>
public sealed class FileHistoryWorkflowTests
{
    private readonly Harness _h = new();

    private FakeFileHistory Fake => _h.FileHistory;

    private static GitRepositoryStatus WithHead(string headId, params GitFileStatus[] files)
    {
        var status = Harness.Status(files);
        return status with { Branch = status.Branch with { HeadId = headId } };
    }

    private async Task<HistoryScope> OpenAsync()
    {
        Fake.Histories["src/a.cs"] = [FakeFileHistory.Revision(3, "edit a", "src/a.cs"), FakeFileHistory.Revision(2, "rename", "src/a.cs", GitFileState.Renamed, "a.cs"), FakeFileHistory.Revision(1, "add", "a.cs", GitFileState.Added)];
        Fake.Uncommitted["src/a.cs"] = new GitCommitFile("src/a.cs", null, GitFileState.Modified) { Added = 3, Deleted = 1 };
        _h.Git.AddRepository(Harness.RepoA, WithHead("head1"));
        await _h.Sessions.OpenAsync(Harness.RepoA);
        return _h.Files.CurrentScope!;
    }

    // Moves HEAD while the next log read is running, the way a commit from a terminal would.
    private void MoveHeadDuringRead() =>
        Fake.LogHook = async _ =>
        {
            Fake.LogHook = null;
            _h.Git.Statuses[Harness.RepoA] = WithHead("head2");
            await _h.Sessions.RefreshAsync();
        };

    [Fact]
    public async Task A_list_from_head_comes_with_the_uncommitted_change_and_a_fixed_start_without()
    {
        var scope = await OpenAsync();

        var head = await _h.Files.LoadAsync(new FileLogRequest(scope, FileHistoryStart.Head, "src/a.cs", 2));
        var fixedStart = await _h.Files.LoadAsync(new FileLogRequest(scope, FileHistoryStart.At(FakeFileHistory.Id(2)), "src/a.cs", 10));

        Assert.Equal(HistoryStatus.Loaded, head.Status);
        Assert.Equal(["edit a", "rename"], head.Value!.Page.Revisions.Select(r => r.Commit.Subject));
        Assert.True(head.Value.Page.HasMore);
        Assert.Equal(3, head.Value.Uncommitted!.Added);
        Assert.Null(fixedStart.Value!.Uncommitted);
        Assert.Equal(["rename", "add"], fixedStart.Value.Page.Revisions.Select(r => r.Commit.Subject));
    }

    [Fact]
    public async Task A_list_from_head_is_obsolete_when_head_moved_while_git_ran()
    {
        var scope = await OpenAsync();
        MoveHeadDuringRead();

        var result = await _h.Files.LoadAsync(new FileLogRequest(scope, FileHistoryStart.Head, "src/a.cs", 10));

        Assert.Equal(HistoryStatus.Obsolete, result.Status);
    }

    [Fact]
    public async Task A_list_from_a_fixed_commit_survives_head_moving()
    {
        var scope = await OpenAsync();
        MoveHeadDuringRead();

        var result = await _h.Files.LoadAsync(new FileLogRequest(scope, FileHistoryStart.At(FakeFileHistory.Id(3)), "src/a.cs", 10));

        Assert.Equal(HistoryStatus.Loaded, result.Status);
    }

    [Fact]
    public async Task Another_session_makes_every_read_obsolete()
    {
        var scope = await OpenAsync();
        var stale = scope with { SessionId = Guid.NewGuid() };

        Assert.Equal(HistoryStatus.Obsolete, (await _h.Files.LoadAsync(new FileLogRequest(stale, FileHistoryStart.At(FakeFileHistory.Id(3)), "src/a.cs", 10))).Status);
        Assert.Equal(HistoryStatus.Obsolete, (await _h.Files.LoadTrackedFilesAsync(stale)).Status);
        Assert.Empty(Fake.LogCalls);
    }

    [Fact]
    public async Task A_git_failure_is_failed_with_its_details()
    {
        var scope = await OpenAsync();
        Fake.Failure = new GitCommandException("Unable to read the file's history.", new GitCommandResult(128, string.Empty, "fatal: bad revision"));

        var result = await _h.Files.LoadAsync(new FileLogRequest(scope, FileHistoryStart.Head, "src/a.cs", 10));

        Assert.Equal(HistoryStatus.Failed, result.Status);
        Assert.Equal("Unable to read the file's history.", result.Message);
        Assert.Contains("bad revision", result.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_commit_row_diffs_through_history_and_the_uncommitted_row_through_the_uncommitted_side()
    {
        var scope = await OpenAsync();
        var revision = Fake.Histories["src/a.cs"][1];

        var commit = await _h.Files.LoadDiffAsync(new FileDiffRequest(scope, revision, "src/a.cs"));
        var uncommitted = await _h.Files.LoadDiffAsync(new FileDiffRequest(scope, null, "src/a.cs"));

        Assert.Equal(HistoryStatus.Loaded, commit.Status);
        Assert.Equal(HistoryStatus.Loaded, uncommitted.Status);
        Assert.Equal(new GitDiffTarget("src/a.cs", null, GitDiffSide.Uncommitted), Assert.Single(_h.Git.DiffCalls).Target);
    }

    [Fact]
    public async Task Blame_and_tracked_files_read_for_the_open_repository()
    {
        var scope = await OpenAsync();
        Fake.Tracked.AddRange(["a.cs", "src/a.cs"]);

        var tracked = await _h.Files.LoadTrackedFilesAsync(scope);
        var blame = await _h.Files.LoadBlameAsync(new FileBlameRequest(scope, FakeFileHistory.Id(3), "src/a.cs", IgnoreWhitespace: true));

        Assert.Equal(["a.cs", "src/a.cs"], tracked.Value);
        Assert.Equal(BlameFileKind.Missing, blame.Value!.Kind);
        Assert.Equal((FakeFileHistory.Id(3), "src/a.cs", true), Assert.Single(Fake.BlameCalls));
    }

    [Fact]
    public async Task Cancelling_a_read_surfaces_as_cancellation()
    {
        var scope = await OpenAsync();
        using var cancel = new CancellationTokenSource();
        Fake.LogHook = token =>
        {
            cancel.Cancel();
            return Task.Delay(Timeout.Infinite, token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _h.Files.LoadAsync(new FileLogRequest(scope, FileHistoryStart.Head, "src/a.cs", 10), cancel.Token));
    }
}
