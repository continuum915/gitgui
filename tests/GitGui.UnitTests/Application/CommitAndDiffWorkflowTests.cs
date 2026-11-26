using GitGui.Application.Commit;
using GitGui.Application.Diff;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class CommitAndDiffWorkflowTests
{
    private readonly Harness _h = new();

    private static CommitRequest Request(GitGui.Application.Sessions.RepositorySnapshot snapshot, string summary = "Add feature", string body = "") =>
        new(snapshot.Session.Id, snapshot.Revision, summary, body);

    [Fact]
    public async Task Commit_runs_for_the_reviewed_snapshot_trims_text_and_refreshes()
    {
        var a = await _h.OpenAAsync(Harness.StagedModified("one.txt"));
        _h.Git.CommitHook = _ =>
        {
            _h.Git.Statuses[Harness.RepoA] = Harness.Status();
            return Task.CompletedTask;
        };

        var outcome = await _h.Commits.CommitAsync(Request(a, "  Add feature  ", "\nWhy it matters\n"));

        Assert.True(outcome.IsSuccess);
        Assert.Contains("abc1234", outcome.Message);
        var call = Assert.Single(_h.Git.CommitCalls);
        Assert.Equal((Harness.RepoA, "Add feature", "Why it matters"), call);
        Assert.Empty(outcome.Snapshot!.Status.Files);
    }

    [Theory]
    [InlineData("", "Enter a commit summary")]
    [InlineData("   ", "Enter a commit summary")]
    [InlineData("line one\nline two", "single line")]
    public async Task Invalid_summaries_are_rejected_before_git_runs(string summary, string expected)
    {
        var a = await _h.OpenAAsync(Harness.StagedModified("one.txt"));

        var outcome = await _h.Commits.CommitAsync(Request(a, summary));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains(expected, outcome.Message);
        Assert.Empty(_h.Git.CommitCalls);
    }

    [Fact]
    public async Task Unstaged_only_changes_explain_why_nothing_can_be_committed()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));

        var outcome = await _h.Commits.CommitAsync(Request(a));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("Nothing is staged", outcome.Message);
        Assert.Empty(_h.Git.CommitCalls);
    }

    [Fact]
    public async Task Conflicts_block_committing()
    {
        var a = await _h.OpenAAsync(
            Harness.StagedModified("ok.txt"),
            Harness.File("c.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true));

        var outcome = await _h.Commits.CommitAsync(Request(a));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("conflicts", outcome.Message);
    }

    [Theory]
    [InlineData(GitOperationKind.Rebase, "rebase")]
    [InlineData(GitOperationKind.CherryPick, "cherry-pick")]
    [InlineData(GitOperationKind.Revert, "revert")]
    public async Task An_operation_in_progress_blocks_committing_with_guidance(GitOperationKind kind, string name)
    {
        _h.Git.AddRepository(Harness.RepoA, Harness.Status(Harness.StagedModified("one.txt")) with { InProgressOperation = kind });
        var a = (await _h.Sessions.OpenAsync(Harness.RepoA)).Snapshot!;

        var outcome = await _h.Commits.CommitAsync(Request(a));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains($"A {name} is in progress", outcome.Message);
        Assert.Contains("abort it from the bar above", outcome.Message);
        Assert.Empty(_h.Git.CommitCalls);
    }

    [Fact]
    public async Task A_missing_git_identity_is_explained_and_commit_is_not_attempted()
    {
        var a = await _h.OpenAAsync(Harness.StagedModified("one.txt"));
        _h.Git.Identity = null;

        var outcome = await _h.Commits.CommitAsync(Request(a));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("user.name", outcome.Message);
        Assert.Contains("Your message is kept", outcome.Message);
        Assert.Empty(_h.Git.CommitCalls);
    }

    [Fact]
    public async Task A_rejecting_hook_keeps_the_index_and_surfaces_the_hook_output()
    {
        var a = await _h.OpenAAsync(Harness.StagedModified("one.txt"));
        _h.Git.CommitFailure = new GitCommandException("Git did not create the commit.", new GitCommandResult(1, "", "pre-commit: lint failed on one.txt"));

        var outcome = await _h.Commits.CommitAsync(Request(a));

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.False(outcome.WriteCompleted);
        Assert.Contains("pre-commit: lint failed", outcome.Details);
        Assert.True(_h.Sessions.Current!.Status.Files.Single().HasStagedChange);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Fact]
    public async Task A_commit_for_content_that_changed_after_review_is_rejected()
    {
        var a = await _h.OpenAAsync(Harness.StagedModified("one.txt"));
        _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.StagedModified("one.txt"), Harness.StagedModified("sneaky.txt"));

        var outcome = await _h.Commits.CommitAsync(Request(a));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("outside the app", outcome.Message);
        Assert.Empty(_h.Git.CommitCalls);
    }

    [Fact]
    public async Task A_cancelled_commit_is_ambiguous_so_writes_stay_blocked_until_refresh()
    {
        var a = await _h.OpenAAsync(Harness.StagedModified("one.txt"));
        using var source = new CancellationTokenSource();
        _h.Git.CommitHook = _ =>
        {
            source.Cancel();
            throw new OperationCanceledException(source.Token);
        };

        var outcome = await _h.Commits.CommitAsync(Request(a), source.Token);

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.True(_h.Sessions.Current!.IsStale);
    }

    // --- diff ---

    private static DiffRequest DiffFor(GitGui.Application.Sessions.RepositorySnapshot s, string path, GitDiffSide side) =>
        new(s.Session.Id, s.Revision, path, side);

    [Fact]
    public async Task Diff_for_the_current_snapshot_loads_through_the_diff_service()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));

        var result = await _h.Diffs.LoadAsync(DiffFor(a, "one.txt", GitDiffSide.WorkingTree));

        Assert.Equal(DiffStatus.Loaded, result.Status);
        Assert.Equal(GitDiffSide.WorkingTree, Assert.Single(_h.Git.DiffCalls).Target.Side);
    }

    [Fact]
    public async Task Untracked_files_use_the_untracked_comparison()
    {
        var a = await _h.OpenAAsync(Harness.File("new.txt", GitFileState.Untracked, GitFileState.Untracked));

        await _h.Diffs.LoadAsync(DiffFor(a, "new.txt", GitDiffSide.WorkingTree));

        Assert.Equal(GitDiffSide.Untracked, Assert.Single(_h.Git.DiffCalls).Target.Side);
    }

    [Fact]
    public async Task Staged_renames_compare_both_paths_and_working_tree_diffs_use_only_the_new_path()
    {
        var rename = Harness.File("new.txt", GitFileState.Renamed, GitFileState.Modified, original: "old.txt");
        var a = await _h.OpenAAsync(rename);

        await _h.Diffs.LoadAsync(DiffFor(a, "new.txt", GitDiffSide.Staged));
        await _h.Diffs.LoadAsync(DiffFor(a, "new.txt", GitDiffSide.WorkingTree));

        Assert.Equal("old.txt", _h.Git.DiffCalls[0].Target.OriginalPath);
        Assert.Null(_h.Git.DiffCalls[1].Target.OriginalPath);
    }

    [Fact]
    public async Task A_diff_requested_for_an_old_revision_is_obsolete_and_never_read()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("one.txt"), Harness.Modified("two.txt"));
        await _h.Sessions.RefreshAsync();

        var result = await _h.Diffs.LoadAsync(DiffFor(a, "one.txt", GitDiffSide.WorkingTree));

        Assert.Equal(DiffStatus.Obsolete, result.Status);
        Assert.Empty(_h.Git.DiffCalls);
    }

    [Fact]
    public async Task A_diff_that_finishes_after_the_snapshot_was_replaced_is_obsolete()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        var gate = new TaskCompletionSource();
        _h.Git.DiffHook = async (_, _) =>
        {
            await gate.Task;
            return new GitDiffContent(GitDiffKind.Text, "late");
        };

        var loading = _h.Diffs.LoadAsync(DiffFor(a, "one.txt", GitDiffSide.WorkingTree));
        _h.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("one.txt"), Harness.Modified("two.txt"));
        await _h.Sessions.RefreshAsync();
        gate.SetResult();

        Assert.Equal(DiffStatus.Obsolete, (await loading).Status);
    }

    [Fact]
    public async Task A_diff_failure_is_reported_with_details_and_cancellation_propagates()
    {
        var a = await _h.OpenAAsync(Harness.Modified("one.txt"));
        _h.Git.DiffHook = (_, _) => throw new GitCommandException("Unable to read the diff.", new GitCommandResult(128, "", "fatal: nope"));

        var failed = await _h.Diffs.LoadAsync(DiffFor(a, "one.txt", GitDiffSide.WorkingTree));

        Assert.Equal(DiffStatus.Failed, failed.Status);
        Assert.Contains("fatal: nope", failed.Details);

        _h.Git.DiffHook = (_, token) => throw new OperationCanceledException(token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _h.Diffs.LoadAsync(DiffFor(a, "one.txt", GitDiffSide.WorkingTree)));
    }
}
