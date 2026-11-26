using GitGui.App.ViewModels;
using GitGui.Application.CommitActions;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The cherry-pick workflow and dialog, its results, and the bar's progress and empty-pick texts.</summary>
public sealed class CherryPickDialogTests
{
    private const string Feature = "refs/heads/feature";
    private readonly Ui _ui = new();

    private CherryPickViewModel Pick => _ui.CherryPick;

    private FakeCommitActions Actions => _ui.H.CommitActions;

    private static GitRepositoryStatus AtHead(params GitFileStatus[] files) => Harness.Status(files) with
    {
        Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = FakeCommitActions.Head }
    };

    private async Task OpenAsync(GitRepositoryStatus? status = null)
    {
        _ui.H.Git.Branches.AddRange([
            new GitBranch("main", "refs/heads/main", "a") { IsCurrent = true },
            new GitBranch("feature", Feature, "b"),
            new GitBranch("origin/feature", "refs/remotes/origin/feature", "c") { IsRemote = true, Remote = "origin" }]);
        await _ui.H.OpenAAsync();
        _ui.H.Git.Statuses[Harness.RepoA] = status ?? AtHead();
        await _ui.H.Sessions.RefreshAsync();
    }

    // Opens the dialog; it waits for the user, so it is not awaited here.
    private async Task<(DialogViewModel Dialog, CherryPickForm Form)> AskAsync(string? source = Feature)
    {
        var previous = _ui.Overlay.Dialog;
        _ = Pick.ShowCommand.ExecuteAsync(source);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: CherryPickForm { IsLoading: false } } shown && !ReferenceEquals(shown, previous));
        var dialog = _ui.Overlay.Dialog!;
        return (dialog, (CherryPickForm)dialog.Body!);
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    private static async Task TickAllNewAsync(CherryPickForm form)
    {
        form.Rows.SelectAllNewCommand.Execute(null);
        await Ui.UntilAsync(() => !form.Check.IsLoading);
    }

    private async Task<RebaseRun> RunAsync(DialogViewModel dialog)
    {
        RebaseRun? picked = null;
        Pick.Picked += (_, run) => picked = run;
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => picked is not null && _ui.Overlay.Toast is not null);
        return picked!;
    }

    [Fact]
    public async Task The_shared_refusals_dim_the_entry_points_with_a_reason()
    {
        Assert.Equal("Open a repository first", Pick.Hint);

        await OpenAsync(AtHead() with { InProgressOperation = GitOperationKind.Merge });
        await Ui.UntilAsync(() => Pick.Hint is not null && Pick.Hint.StartsWith("A merge is in progress", StringComparison.Ordinal));
        Assert.False(Pick.ShowCommand.CanExecute(null));
        var row = PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace).Single(item => item.Label == "Cherry-pick from a branch…");
        Assert.Equal(Pick.Hint, row.Reason!());

        Assert.Equal("This branch has no commits yet, so there is nothing to cherry-pick onto.",
            CherryPickWorkflow.Refusal(AtHead() with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0, IsUnborn: true) }));
        Assert.Equal("Resolve the conflicts before cherry-picking.", CherryPickWorkflow.Refusal(AtHead() with { HasConflicts = true }));
    }

    [Fact]
    public async Task The_dialog_lists_the_branch_commits_with_nothing_ticked()
    {
        await OpenAsync();

        var (dialog, form) = await AskAsync();

        Assert.Equal("Cherry-pick onto main", dialog.Title);
        Assert.Equal("feature", form.Selected!.Name);
        Assert.Equal(Feature, Assert.Single(Actions.CandidateCalls));
        Assert.Equal("Commits on feature that main doesn't have, newest first", form.ListTitle);
        Assert.Equal(4, form.Rows.Rows.Count);
        Assert.All(form.Rows.Rows, row => Assert.False(row.IsTicked));
        var applied = form.Rows.Rows[1];
        Assert.True(applied.IsDimmed);
        Assert.Equal("already in main", applied.Note);
        var merge = form.Rows.Rows[2];
        Assert.False(merge.CanTick);
        Assert.Equal("merge", merge.Note);
        Assert.Equal("Merge commits can't be cherry-picked here", merge.Tooltip);
        Assert.Equal("Tick the commits to cherry-pick.", form.Summary);
        Assert.Equal("git cherry-pick", dialog.Command);
        Assert.Null(form.Check.Line);
        Assert.False(form.CanSubmit);
        Assert.Null(form.LeftoverCallout);
        Assert.Null(form.DirtyNote);
    }

    [Fact]
    public async Task Select_all_new_ticks_only_what_can_be_picked_and_previews_oldest_first()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync();

        await TickAllNewAsync(form);

        Assert.Equal([true, false, false, true], form.Rows.Rows.Select(row => row.IsTicked));
        Assert.Equal("2 commits, applied oldest first", form.Summary);
        Assert.Equal("git cherry-pick --empty=drop 3f9a2c1 c2d95f3", dialog.Command);
        Assert.Equal(form.Rows.Ticked, Actions.PreviewCalls.Last());
        Assert.Equal("No conflicts expected", form.Check.Line);
        Assert.True(form.Check.IsClean);
        Assert.Equal(DialogTone.Info, dialog.Tone);
        Assert.True(form.CanSubmit);
        Assert.False(form.Rows.SelectAllNewCommand.CanExecute(null));

        form.Rows.Rows[1].IsTicked = true; // an applied row can't be ticked, whatever the view sends
        Assert.False(form.Rows.Rows[1].IsTicked);
        form.Rows.Rows[0].IsTicked = false;
        await Ui.UntilAsync(() => !form.Check.IsLoading);
        Assert.Equal("1 commit", form.Summary);
        Assert.Equal("git cherry-pick --empty=drop 3f9a2c1", dialog.Command);
    }

    [Fact]
    public async Task A_conflict_preview_warns_without_blocking()
    {
        await OpenAsync();
        Actions.StopsAt = (candidates, ids) => new RebaseStop(2, new RebaseCommit(ids[0], "Show the audit trail in the report"), ["a.txt", "b.txt"]);
        var (dialog, form) = await AskAsync();

        await TickAllNewAsync(form);

        Assert.Equal("Stops at commit 2 of 2 (Show the audit trail in the report) with conflicts in 2 files.", form.Check.Line);
        Assert.Equal(["a.txt", "b.txt"], form.Check.ConflictPaths);
        Assert.True(form.Check.HasConflict);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.True(form.CanSubmit); // warn, don't restrict
        Assert.Equal("Stops at commit 1 of 3 (x) with conflicts in 1 file. Later commits may conflict too.",
            CherryPickCheck.Text(FakeCommitActions.Make() with { StopsAt = new RebaseStop(1, new RebaseCommit("abc1234", "x"), ["a"]) }, 3));
    }

    [Fact]
    public async Task Leftover_list_dirty_tree_and_detached_head_are_shown()
    {
        await OpenAsync(AtHead(Harness.Modified("a.txt")) with
        {
            Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0) { HeadId = FakeCommitActions.Head }
        });
        Actions.Candidates[Feature] = FakeCommitActions.Make(leftover: true, more: 12);

        var (dialog, form) = await AskAsync();
        await TickAllNewAsync(form);

        Assert.Equal("Cherry-pick onto detached HEAD (3f2a91c)", dialog.Title);
        Assert.Equal("An earlier cherry-pick or revert left a list of commits behind. Starting clears it.", form.LeftoverCallout!.Text);
        Assert.Equal(CalloutKind.Info, form.LeftoverCallout.Kind);
        Assert.StartsWith("You have uncommitted changes.", form.DirtyNote, StringComparison.Ordinal);
        Assert.Equal("and 12 more", form.More);
        Assert.True(form.Request!.ClearLeftover);
    }

    [Fact]
    public async Task Picking_runs_the_request_remembers_x_and_reports_the_dropped_count()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync();
        await TickAllNewAsync(form);
        form.SourceLine = true;
        Assert.Equal("git cherry-pick --empty=drop -x 3f9a2c1 c2d95f3", dialog.Command);
        Actions.Result = new RebaseResult(RebaseOutcome.Replayed, 2, 2, []) { Added = 1 };

        var run = await RunAsync(dialog);

        var request = Assert.Single(Actions.CherryPickCalls);
        Assert.Equal(form.Rows.Ticked, request.CommitIds);
        Assert.True(request.AddSourceLine);
        Assert.False(request.ClearLeftover);
        Assert.True(run.Outcome.IsSuccess);
        Assert.Equal("Cherry-picked 1 commit onto main · 1 was already there and was dropped", _ui.Overlay.Toast!.Message);
        Assert.True(_ui.H.Git.SavedStates.Last().CherryPickSourceLine);

        var (_, again) = await AskAsync();
        Assert.True(again.SourceLine);
    }

    [Fact]
    public async Task A_pick_that_stops_selects_the_first_conflict_and_says_where()
    {
        await OpenAsync();
        var conflicted = AtHead(Harness.File("a.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true)) with
        {
            InProgressOperation = GitOperationKind.CherryPick,
            Operation = new GitOperationProgress(GitOperationKind.CherryPick) { Source = "c2d95f3", Remaining = 1 }
        };
        Actions.Picked = _ => _ui.H.Git.Statuses[Harness.RepoA] = conflicted;
        Actions.Result = new RebaseResult(RebaseOutcome.Stopped, 2, 3, ["a.txt", "b.txt"]);
        var (dialog, form) = await AskAsync();
        await TickAllNewAsync(form);

        await RunAsync(dialog);
        await Ui.UntilAsync(() => _ui.Changes.SelectedWorking?.Path == "a.txt");

        Assert.Equal("Stopped at commit 2 of 3 · 2 files have conflicts", _ui.Overlay.Toast!.Message);
        Assert.True(_ui.Overlay.Toast.IsWarning);
        Assert.Equal("Cherry-picking c2d95f3", _ui.Operation.Title);
        Assert.Equal("1 more after this · 1 conflict left", _ui.Operation.Detail);
    }

    [Fact]
    public async Task A_moved_head_since_the_read_changes_nothing()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync();
        await TickAllNewAsync(form);
        _ui.H.Git.Statuses[Harness.RepoA] = AtHead() with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = "moved" } };
        await _ui.H.Sessions.RefreshAsync(); // seen by the app, so only the HEAD check can catch it

        await RunAsync(dialog);

        Assert.Empty(Actions.CherryPickCalls);
        Assert.Contains("main moved since the commits were read. Nothing was changed", _ui.Overlay.Toast!.Message, StringComparison.Ordinal);
        Assert.True(_ui.Overlay.Toast.IsWarning);
    }

    [Fact]
    public async Task Git_refusing_over_a_dirty_file_is_a_warning_with_its_reason()
    {
        await OpenAsync(AtHead(Harness.Modified("a.txt")));
        Actions.CherryPickFailure = new GitCommandException(
            "Git refused the cherry-pick. Nothing was changed.",
            new GitCommandResult(128, "", "error: Your local changes to the following files would be overwritten by merge:\n\ta.txt"),
            isRefusal: true);
        var (dialog, form) = await AskAsync();
        await TickAllNewAsync(form);

        var run = await RunAsync(dialog);

        Assert.Equal(GitGui.Application.Operations.OperationStatus.Rejected, run.Outcome.Status);
        Assert.True(_ui.Overlay.Toast!.IsWarning);
        Assert.Contains("would be overwritten", run.Outcome.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_branch_that_cannot_be_read_says_why()
    {
        await OpenAsync();
        Actions.CandidatesFailure = new GitCommandException("feature no longer names a commit. Refresh and choose again.", new GitCommandResult(1, "", ""), isRefusal: true);

        var (_, form) = await AskAsync();

        Assert.Equal("feature no longer names a commit. Refresh and choose again.", form.ProblemCallout!.Text);
        Assert.Empty(form.Rows.Rows);
        Assert.False(form.CanSubmit);
    }

    [Theory]
    [InlineData(RebaseOutcome.Replayed, 3, 3, "Cherry-picked 3 commits onto main")]
    [InlineData(RebaseOutcome.Replayed, 3, 1, "Cherry-picked 1 commit onto main · 2 were already there and were dropped")]
    [InlineData(RebaseOutcome.UpToDate, 2, 0, "Nothing was cherry-picked: all 2 commits are already in main")]
    [InlineData(RebaseOutcome.UpToDate, 1, 0, "Nothing was cherry-picked: the commit is already in main")]
    public void The_toast_counts_what_was_added(RebaseOutcome outcome, int picked, int added, string message) =>
        Assert.Equal(message, CherryPickWorkflow.Message(new RebaseResult(outcome, picked, picked, []) { Added = added }, "main", picked));

    [Fact]
    public async Task An_empty_pick_says_so_and_only_skip_goes_on()
    {
        await OpenAsync(AtHead(Harness.Modified("notes.txt")) with
        {
            InProgressOperation = GitOperationKind.CherryPick,
            Operation = new GitOperationProgress(GitOperationKind.CherryPick) { Source = "8b41e07", CurrentCommitId = "8b41e07a" + new string('0', 32) }
        });
        await Ui.UntilAsync(() => _ui.Operation.IsVisible);

        Assert.Equal("8b41e07 has no changes left after your resolution", _ui.Operation.Hint);
        Assert.Equal("Nothing to commit: skip it", _ui.Operation.Steps.ContinueHint);
        Assert.False(_ui.Operation.Steps.ContinueCommand.CanExecute(null));
        Assert.True(_ui.Operation.Steps.SkipCommand.CanExecute(null));
        Assert.Equal("Stopped at commit 1 of 2 · it has no changes left to add to main",
            CherryPickWorkflow.Message(new RebaseResult(RebaseOutcome.Empty, 1, 2, []), "main", 2));
    }
}
