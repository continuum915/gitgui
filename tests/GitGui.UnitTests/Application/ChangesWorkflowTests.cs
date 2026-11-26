using GitGui.Application.Changes;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class ChangesWorkflowTests
{
    private readonly Harness _h = new();

    [Fact]
    public async Task Stage_targets_the_validated_session_root_and_exact_paths_then_refreshes()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        // Git changes the index while staging; the status read afterwards reflects it.
        _h.Git.IndexHook = _ =>
        {
            _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.StagedModified("one.txt"));
            return Task.CompletedTask;
        };

        var outcome = await _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));

        Assert.True(outcome.IsSuccess);
        var call = Assert.Single(_h.Git.IndexCalls);
        Assert.Equal(("stage", Harness.RepoA), (call.Operation, call.Root));
        Assert.Equal(["one.txt"], call.Paths);
        Assert.True(outcome.Snapshot!.Status.Files.Single().HasStagedChange);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Fact]
    public async Task An_action_from_repository_A_never_reaches_B_even_after_a_failed_open_of_B()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        await _h.Sessions.OpenAsync(Harness.RepoB);

        await _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));

        Assert.Equal(Harness.RepoA, Assert.Single(_h.Git.IndexCalls).Root);
    }

    [Fact]
    public async Task An_action_captured_for_a_replaced_session_is_rejected_before_the_index_is_touched()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.AddRepository(Harness.RepoB, Harness.Status(Harness.Modified("one.txt")));
        await _h.Sessions.OpenAsync(Harness.RepoB);

        var outcome = await _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("no longer active", outcome.Message);
        Assert.Empty(_h.Git.IndexCalls);
    }

    [Fact]
    public async Task An_action_for_an_old_revision_is_rejected_with_refresh_guidance()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("one.txt"), Harness.Modified("two.txt"));
        await _h.Sessions.RefreshAsync();

        var outcome = await _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("Review the current list", outcome.Message);
        Assert.Empty(_h.Git.IndexCalls);
    }

    [Fact]
    public async Task Files_changed_by_another_tool_are_detected_at_the_mutation_boundary()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        // A terminal or editor changes the repository after the user reviewed it, with no app refresh in between.
        _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("one.txt"), Harness.Modified("surprise.txt"));

        var outcome = await _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("outside the app", outcome.Message);
        Assert.Empty(_h.Git.IndexCalls);
        Assert.Equal(2, _h.Sessions.Current!.Status.Files.Count);
        Assert.Same(_h.Sessions.Current, outcome.Snapshot);
    }

    [Fact]
    public async Task Stale_status_blocks_mutation_until_a_refresh_succeeds()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.StatusFailure = new InvalidOperationException("locked");
        await _h.Sessions.RefreshAsync();
        _h.Git.StatusFailure = null;

        var blocked = await _h.Changes.ApplyAsync(_h.Stage(_h.Sessions.Current!, "one.txt"));
        await _h.Sessions.RefreshAsync();
        var allowed = await _h.Changes.ApplyAsync(_h.Stage(_h.Sessions.Current!, "one.txt"));

        Assert.Equal(OperationStatus.Rejected, blocked.Status);
        Assert.Contains("outdated", blocked.Message);
        Assert.True(allowed.IsSuccess);
        Assert.Single(_h.Git.IndexCalls);
        Assert.NotEqual(a.Revision, _h.Sessions.Current!.Revision);
    }

    [Fact]
    public async Task Overlapping_actions_are_rejected_not_queued_and_only_one_reaches_git()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"), Harness.Modified("two.txt"));
        var gate = new TaskCompletionSource();
        _h.Git.IndexHook = _ => gate.Task;

        var first = _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));
        var second = await _h.Changes.ApplyAsync(_h.Stage(a, "two.txt"));
        var open = await _h.Sessions.OpenAsync(Harness.RepoA);
        gate.SetResult();
        var firstOutcome = await first;

        Assert.Equal(OperationStatus.Rejected, second.Status);
        Assert.Equal(OperationStatus.Rejected, open.Status);
        Assert.True(firstOutcome.IsSuccess);
        Assert.Equal("one.txt", Assert.Single(Assert.Single(_h.Git.IndexCalls).Paths));
    }

    [Fact]
    public async Task Cancellation_keeps_the_window_busy_until_git_actually_finishes_then_blocks_writes_until_refresh()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        var gate = new TaskCompletionSource();
        _h.Git.IndexHook = async token =>
        {
            await gate.Task; // the process is still running even though cancellation was requested
            token.ThrowIfCancellationRequested();
        };
        using var source = new CancellationTokenSource();

        var running = _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"), source.Token);
        source.Cancel();
        var duringCancel = await _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));

        Assert.Equal(OperationStatus.Rejected, duringCancel.Status);
        Assert.True(_h.Coordinator.IsBusy);
        Assert.False(running.IsCompleted);

        gate.SetResult();
        var outcome = await running;

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Contains("may or may not", outcome.Message);
        Assert.False(_h.Coordinator.IsBusy);
        Assert.True(_h.Sessions.Current!.IsStale);

        _h.Git.IndexHook = null;
        var afterwards = await _h.Changes.ApplyAsync(_h.Stage(_h.Sessions.Current, "one.txt"));
        Assert.Equal(OperationStatus.Rejected, afterwards.Status);

        await _h.Sessions.RefreshAsync();
        Assert.True((await _h.Changes.ApplyAsync(_h.Stage(_h.Sessions.Current!, "one.txt"))).IsSuccess);
    }

    [Fact]
    public async Task A_git_failure_reports_details_releases_admission_and_allows_the_next_operation()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.IndexFailure = new GitCommandException("Unable to stage the selected file(s).", new GitCommandResult(128, "", "fatal: Unable to create '.git/index.lock'"));

        var outcome = await _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Equal("Unable to stage the selected file(s).", outcome.Message);
        Assert.Contains("index.lock", outcome.Details);
        Assert.False(outcome.WriteCompleted);
        Assert.False(_h.Coordinator.IsBusy);

        _h.Git.IndexFailure = null;
        Assert.True((await _h.Changes.ApplyAsync(_h.Stage(_h.Sessions.Current!, "one.txt"))).IsSuccess);
    }

    [Fact]
    public async Task A_completed_write_followed_by_a_failed_refresh_is_reported_as_done_and_not_to_be_retried()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.IndexHook = _ =>
        {
            _h.Git.StatusFailure = new InvalidOperationException("status exploded");
            return Task.CompletedTask;
        };

        var outcome = await _h.Changes.ApplyAsync(_h.Stage(a, "one.txt"));

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.True(outcome.WriteCompleted);
        Assert.Contains("Staged 'one.txt'", outcome.Message);
        Assert.Contains("do not repeat", outcome.Message);
        Assert.True(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task Unstaging_a_renamed_file_restores_both_the_old_and_new_paths()
    {
        var rename = Harness.File("new.txt", GitFileState.Renamed, GitFileState.Unmodified, original: "old.txt");
        var a = await _h.OpenAAsync(rename);

        await _h.Changes.ApplyAsync(_h.Unstage(a, "new.txt"));

        Assert.Equal(["old.txt", "new.txt"], Assert.Single(_h.Git.IndexCalls).Paths);
    }

    [Fact]
    public async Task Bulk_actions_send_every_listed_path_in_one_request()
    {
        var a = await _h.OpenAAsync(Harness.Modified("a.txt"), Harness.Modified("b.txt"), Harness.Modified("c.txt"));

        await _h.Changes.ApplyAsync(_h.Stage(a, "a.txt", "b.txt", "c.txt"));

        Assert.Equal(["a.txt", "b.txt", "c.txt"], Assert.Single(_h.Git.IndexCalls).Paths);
    }

    [Theory]
    [InlineData("missing.txt", "no longer listed")]
    [InlineData("conflict.txt", "merge conflicts")]
    [InlineData("staged.txt", "nothing to stage")]
    public async Task Unsupported_targets_are_rejected_without_touching_git(string path, string expected)
    {
        var a = await _h.OpenAAsync(
            Harness.File("conflict.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true),
            Harness.StagedModified("staged.txt"));

        var outcome = await _h.Changes.ApplyAsync(_h.Stage(a, path));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains(expected, outcome.Message);
        Assert.Empty(_h.Git.IndexCalls);
    }

    [Fact]
    public async Task An_empty_request_is_rejected()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));

        var outcome = await _h.Changes.ApplyAsync(_h.Stage(a));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Empty(_h.Git.IndexCalls);
    }
}
