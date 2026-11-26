using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class RepositorySessionTests
{
    private readonly Harness _h = new();

    [Fact]
    public async Task Opening_a_nested_folder_resolves_the_root_and_uses_one_executable_everywhere()
    {
        _h.Git.AddRepository(Harness.RepoA, Harness.Status(), @"C:\repos\a\src\deep");

        var outcome = await _h.Sessions.OpenAsync(@"C:\repos\a\src\deep");

        Assert.True(outcome.IsSuccess);
        Assert.Equal(Harness.RepoA, outcome.Snapshot!.Session.Root);
        Assert.Same(_h.Git.Executable, outcome.Snapshot.Session.Executable);
        Assert.Same(_h.Git.Executable, Assert.Single(_h.Git.LocatorExecutables));
        Assert.Same(_h.Git.Executable, Assert.Single(_h.Git.StatusCalls).Executable);
    }

    [Fact]
    public async Task The_executable_is_resolved_once_per_window()
    {
        _h.Git.AddRepository(Harness.RepoA, Harness.Status());
        _h.Git.AddRepository(Harness.RepoB, Harness.Status());

        await _h.Sessions.OpenAsync(Harness.RepoA);
        await _h.Sessions.OpenAsync(Harness.RepoB);

        Assert.Equal(1, _h.Git.ResolveCalls);
    }

    [Fact]
    public async Task A_failed_open_names_the_attempted_path_and_keeps_the_previous_session_usable()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));

        var outcome = await _h.Sessions.OpenAsync(@"C:\not\a\repo");

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Contains(@"C:\not\a\repo", outcome.Message);
        Assert.Contains(Harness.RepoA, outcome.Message);
        Assert.Same(a, _h.Sessions.Current);
        Assert.Same(a, outcome.Snapshot);
    }

    [Fact]
    public async Task A_failed_first_open_leaves_no_active_session()
    {
        var outcome = await _h.Sessions.OpenAsync(@"C:\not\a\repo");

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Null(_h.Sessions.Current);
    }

    [Fact]
    public async Task Refresh_with_unchanged_content_keeps_the_same_revision_and_publishes_nothing()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        var published = 0;
        _h.Sessions.SnapshotChanged += (_, _) => published++;

        var outcome = await _h.Sessions.RefreshAsync();

        Assert.True(outcome.IsSuccess);
        Assert.Equal(a.Revision, outcome.Snapshot!.Revision);
        Assert.Equal(0, published);
    }

    [Fact]
    public async Task Refresh_with_changes_publishes_a_new_revision_for_the_same_session()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("one.txt"), Harness.Modified("two.txt"));

        var outcome = await _h.Sessions.RefreshAsync();

        Assert.Equal(a.Session.Id, outcome.Snapshot!.Session.Id);
        Assert.True(outcome.Snapshot.Revision > a.Revision);
        Assert.Equal(2, outcome.Snapshot.Status.Files.Count);
    }

    [Fact]
    public async Task A_failed_refresh_keeps_the_last_status_but_marks_it_stale()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.StatusFailure = new InvalidOperationException("index locked");

        var outcome = await _h.Sessions.RefreshAsync();

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Contains("index locked", outcome.Message);
        Assert.True(_h.Sessions.Current!.IsStale);
        Assert.Equal(a.Status.Files, _h.Sessions.Current.Status.Files);
        Assert.True(_h.Sessions.Current.Revision > a.Revision);
    }

    [Fact]
    public async Task A_successful_refresh_clears_staleness()
    {
        await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Sessions.MarkStale();

        await _h.Sessions.RefreshAsync();

        Assert.False(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task Structured_git_details_are_kept_separate_from_the_concise_message()
    {
        await _h.OpenAAsync();
        _h.Git.StatusFailure = new GitCommandException("Unable to read repository status.", new GitCommandResult(128, "", "fatal: bad object https://user:secret@host/x.git"));

        var outcome = await _h.Sessions.RefreshAsync();

        Assert.Equal("Could not refresh status: Unable to read repository status. The last known status is shown and marked outdated.", outcome.Message);
        Assert.Contains("fatal: bad object", outcome.Details);
        Assert.DoesNotContain("secret", outcome.Details);
    }

    [Fact]
    public async Task A_cancelled_refresh_is_reported_as_cancellation_not_failure()
    {
        await _h.OpenAAsync();
        using var source = new CancellationTokenSource();
        _h.Git.StatusHook = (_, _) =>
        {
            source.Cancel();
            return Task.CompletedTask;
        };

        var outcome = await _h.Sessions.RefreshAsync(source.Token);

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.True(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task A_read_that_finishes_after_close_is_not_published()
    {
        await _h.OpenAAsync(Harness.Modified("one.txt"));
        var gate = new TaskCompletionSource();
        _h.Git.StatusHook = (_, _) => gate.Task;
        _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("changed.txt"));
        var published = 0;
        _h.Sessions.SnapshotChanged += (_, _) => published++;

        var refresh = _h.Sessions.RefreshAsync();
        _h.Sessions.Close();
        gate.SetResult();
        var outcome = await refresh;

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal(0, published);
        Assert.Equal("one.txt", _h.Sessions.Current!.Status.Files.Single().Path);
    }

    [Fact]
    public async Task Shutdown_cancels_an_in_flight_read_and_nothing_is_published_afterwards()
    {
        await _h.OpenAAsync();
        var gate = new TaskCompletionSource();
        _h.Git.StatusHook = (_, _) => gate.Task;
        _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("late.txt"));
        var published = 0;
        _h.Sessions.SnapshotChanged += (_, _) => published++;

        var refresh = _h.Sessions.RefreshAsync();
        _h.Coordinator.Shutdown();
        gate.SetResult();
        var outcome = await refresh;

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Empty(_h.Sessions.Current!.Status.Files);
        Assert.Equal(0, published);
    }

    [Fact]
    public async Task Open_and_refresh_are_rejected_while_another_operation_runs()
    {
        await _h.OpenAAsync();
        var gate = new TaskCompletionSource();
        _h.Git.StatusHook = (_, _) => gate.Task;
        _h.Git.AddRepository(Harness.RepoB, Harness.Status());

        var running = _h.Sessions.RefreshAsync();
        var open = await _h.Sessions.OpenAsync(Harness.RepoB);
        var refresh = await _h.Sessions.RefreshAsync();
        gate.SetResult();
        await running;

        Assert.Equal(OperationStatus.Rejected, open.Status);
        Assert.Equal(OperationStatus.Rejected, refresh.Status);
        Assert.Equal(Harness.RepoA, _h.Sessions.Current!.Session.Root);
    }

    [Fact]
    public async Task Published_snapshots_cannot_be_changed_through_the_original_status_list()
    {
        var files = new List<GitFileStatus> { Harness.Modified("one.txt") };
        _h.Git.AddRepository(Harness.RepoA, new GitRepositoryStatus(new GitRepositoryBranchStatus("main", null, 0, 0), files, false));

        var outcome = await _h.Sessions.OpenAsync(Harness.RepoA);
        files.Add(Harness.Modified("sneaky.txt"));

        Assert.Single(outcome.Snapshot!.Status.Files);
    }

    [Fact]
    public async Task Refresh_before_any_open_is_rejected()
    {
        var outcome = await _h.Sessions.RefreshAsync();

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
    }

    [Fact]
    public async Task An_old_git_still_opens_the_repository_but_the_message_warns()
    {
        _h.Git.Executable = new GitExecutableInfo("fake-git", "2.20.1.windows.1", GitExecutableSourceKind.SystemDiscovered);
        _h.Git.AddRepository(Harness.RepoA, Harness.Status());

        var outcome = await _h.Sessions.OpenAsync(Harness.RepoA);

        Assert.True(outcome.IsSuccess);
        Assert.NotNull(outcome.Snapshot);
        Assert.Contains("older than 2.23.0", outcome.Message);
    }

    [Fact]
    public async Task An_unreadable_git_version_opens_without_a_warning()
    {
        _h.Git.Executable = new GitExecutableInfo("fake-git", "unknown", GitExecutableSourceKind.SystemDiscovered);
        _h.Git.AddRepository(Harness.RepoA, Harness.Status());

        var outcome = await _h.Sessions.OpenAsync(Harness.RepoA);

        Assert.True(outcome.IsSuccess);
        Assert.Equal($"Opened {Harness.RepoA}.", outcome.Message);
    }

    [Fact]
    public async Task A_new_commit_made_elsewhere_publishes_a_new_revision_even_when_no_file_changed()
    {
        var before = await _h.OpenAAsync();
        var moved = Harness.Status() with { Branch = Harness.Status().Branch with { HeadId = "abc123" } };
        _h.Git.Statuses[Harness.RepoA] = moved;

        var outcome = await _h.Sessions.RefreshAsync();

        Assert.True(outcome.Snapshot!.Revision > before.Revision);
        Assert.Equal("abc123", outcome.Snapshot.Status.Branch.HeadId);
    }
}
