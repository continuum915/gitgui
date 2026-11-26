using GitGui.App.ViewModels;
using GitGui.Application.Changes;
using GitGui.Application.Commit;
using GitGui.Application.Operations;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Mark resolved / Keep / Delete, the merge message in the composer, and Commit merge.</summary>
public sealed class ResolveAndCommitMergeTests
{
    private const string Head = "b81d07e0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";
    private readonly Ui _ui = new();

    private static GitFileStatus Conflict(string path, GitFileState ours = GitFileState.UpdatedButUnmerged, GitFileState theirs = GitFileState.UpdatedButUnmerged) =>
        Harness.File(path, ours, theirs, unmerged: true);

    private static GitRepositoryStatus Merging(params GitFileStatus[] files) => Harness.Status(files) with
    {
        Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = Head },
        InProgressOperation = GitOperationKind.Merge,
        Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "feature" }
    };

    private async Task OpenAsync(GitRepositoryStatus status)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, status);
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Ui.UntilAsync(() => _ui.Changes.ConflictCount == status.Files.Count(file => file.IsUnmerged));
    }

    private async Task RefreshAsync(GitRepositoryStatus status)
    {
        _ui.H.Git.Statuses[Harness.RepoA] = status;
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => _ui.H.Sessions.Current?.Status.SameContentAs(status) == true);
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    [Fact]
    public void Marker_lines_are_found_but_markdown_underlines_are_not()
    {
        string[] lines = ["a", "<<<<<<< HEAD", "ours", "||||||| base", "=======", "theirs", ">>>>>>> feature", "Title", "===========", "<<<<<<<<"];

        Assert.Equal([2, 4, 5, 7], ConflictMarkers.Find(lines));
    }

    [Fact]
    public async Task Mark_resolved_with_markers_left_asks_first_and_cancel_stages_nothing()
    {
        await OpenAsync(Merging(Conflict("a.txt")));
        _ui.H.Git.Markers["a.txt"] = [3, 7, 9, 12, 20, 31];

        _ = _ui.ConflictActions.MarkResolvedCommand.ExecuteAsync("a.txt");
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var dialog = _ui.Overlay.Dialog!;

        Assert.Equal("a.txt still has conflict markers", dialog.Title);
        Assert.Contains("Lines 3, 7, 9, 12, 20 and 1 more", dialog.Callouts[0].Text);
        Assert.Equal("git add -- a.txt", dialog.Command);
        Choose(dialog, "cancel");
        await Ui.UntilAsync(() => _ui.ConflictActions.MarkResolvedCommand.CanExecute("a.txt"));
        Assert.Empty(_ui.H.Git.IndexCalls);
    }

    [Fact]
    public async Task Mark_resolved_stages_the_file_and_selects_the_next_conflict()
    {
        await OpenAsync(Merging(Conflict("a.txt"), Conflict("b.txt")));
        _ui.Changes.SelectedWorking = _ui.Changes.Conflicts[0];
        _ui.H.Git.IndexHook = _ => { _ui.H.Git.Statuses[Harness.RepoA] = Merging(Harness.StagedModified("a.txt"), Conflict("b.txt")); return Task.CompletedTask; };

        await _ui.ConflictActions.MarkResolvedCommand.ExecuteAsync("a.txt");
        await Ui.UntilAsync(() => _ui.Changes.SelectedWorking?.Path == "b.txt");

        Assert.Equal("stage", _ui.H.Git.IndexCalls[0].Operation);
        Assert.Equal(["a.txt"], _ui.H.Git.IndexCalls[0].Paths);
        Assert.Equal("Marked 'a.txt' resolved · 1 conflict left", _ui.State.Message);
        Assert.Equal(ChangeSection.Conflict, _ui.Changes.SelectedWorking!.Section);
    }

    [Fact]
    public async Task A_delete_conflict_offers_keep_and_delete_and_delete_asks_first()
    {
        await OpenAsync(Merging(Conflict("gone.txt", theirs: GitFileState.Deleted), Conflict("both.txt", GitFileState.Deleted, GitFileState.Deleted)));
        var byThem = new ConflictedFileViewModel(_ui.Changes.Conflicts[0], _ui.Diff, _ui.ConflictActions);
        var both = new ConflictedFileViewModel(_ui.Changes.Conflicts[1], _ui.Diff, _ui.ConflictActions);

        Assert.Equal((true, true, false), (byThem.IsDeleteConflict, byThem.CanKeep, byThem.CanMarkResolved));
        Assert.StartsWith("The other side deleted this file", byThem.Guidance);
        Assert.False(both.CanKeep);

        _ = _ui.ConflictActions.DeleteCommand.ExecuteAsync("gone.txt");
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        Assert.Equal("git rm -- gone.txt", _ui.Overlay.Dialog!.Command);
        Choose(_ui.Overlay.Dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Git.IndexCalls.Count == 1);

        Assert.Equal("remove", _ui.H.Git.IndexCalls[0].Operation);
        var snapshot = _ui.H.Sessions.Current!;
        var keepBoth = await _ui.H.Conflicts.ResolveAsync(new ConflictRequest(snapshot.Session.Id, snapshot.Revision, "both.txt", ConflictResolution.Keep));
        Assert.Contains("no version to keep", keepBoth.Message);
    }

    [Fact]
    public async Task The_composer_says_commit_merge_and_waits_for_the_conflicts()
    {
        await OpenAsync(Merging(Conflict("a.txt"), Conflict("b.txt")));
        _ui.Commit.Summary = "Merge branch 'feature'";

        Assert.Equal("Commit merge", _ui.Commit.CommitLabel);
        Assert.Equal("Resolve 2 conflicts first", _ui.Commit.Hint);
        Assert.False(_ui.Operation.CommitMergeCommand.CanExecute(null));
        Assert.Equal("Resolve each conflict below, then Mark resolved.", _ui.Operation.Hint);

        await RefreshAsync(Merging());
        await Ui.UntilAsync(() => _ui.Commit.Hint is null);

        Assert.True(_ui.Operation.CommitMergeCommand.CanExecute(null));
        Assert.Equal("Commit the merge to finish it.", _ui.Operation.Hint);
    }

    [Fact]
    public async Task Committing_the_merge_says_what_was_merged()
    {
        await OpenAsync(Merging());
        var snapshot = _ui.H.Sessions.Current!;

        var outcome = await _ui.H.Commits.CommitAsync(new CommitRequest(snapshot.Session.Id, snapshot.Revision, "Merge branch 'feature'", string.Empty));
        var amend = await _ui.H.Commits.CommitAsync(new CommitRequest(snapshot.Session.Id, outcome.Snapshot!.Revision, "x", string.Empty) { Amend = true });

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.StartsWith("Merged feature into main · ", outcome.Message);
        Assert.Contains("Commit the merge, or abort it", amend.Message);
    }

    [Fact]
    public async Task An_empty_composer_gets_the_merge_message_once_and_an_abort_takes_it_away()
    {
        _ui.H.Merge.Message = "Merge branch 'feature'\n\nConflicts resolved by hand.";
        await OpenAsync(Merging(Conflict("a.txt")));
        await Ui.UntilAsync(() => _ui.Commit.Summary.Length > 0);

        Assert.Equal(("Merge branch 'feature'", "Conflicts resolved by hand."), (_ui.Commit.Summary, _ui.Commit.Body));

        _ui.Commit.Summary = string.Empty;
        _ui.Commit.Body = string.Empty;
        await RefreshAsync(Merging(Conflict("a.txt"), Conflict("b.txt")));
        Assert.Equal(string.Empty, _ui.Commit.Summary); // a cleared message is not put back

        _ui.H.Merge.Message = "Merge branch 'other'";
        await RefreshAsync(Merging(Conflict("a.txt")));
        await Ui.UntilAsync(() => _ui.Commit.Summary == "Merge branch 'other'");
        await RefreshAsync(Harness.Status());
        await Ui.UntilAsync(() => _ui.Commit.Summary.Length == 0);
    }

    [Fact]
    public async Task A_typed_draft_is_never_replaced()
    {
        _ui.H.Merge.Message = "Merge branch 'feature'";
        await OpenAsync(Harness.Status());
        _ui.Commit.Summary = "My own words";

        await RefreshAsync(Merging(Conflict("a.txt")));

        Assert.Equal("My own words", _ui.Commit.Summary);
    }

    [Fact]
    public async Task The_bar_s_commit_merge_shows_changes_and_focuses_the_summary()
    {
        await OpenAsync(Merging());
        var focused = false;
        _ui.Commit.FocusRequested += (_, _) => focused = true;
        _ui.Workspace.ShowHistoryCommand.Execute(null);

        await _ui.Operation.CommitMergeCommand.ExecuteAsync(null);

        Assert.True(focused);
        Assert.True(_ui.Workspace.IsChanges);
    }

    [Fact]
    public void A_prepared_message_splits_into_summary_and_description() =>
        Assert.Equal(new CommitDraft("Squashed commit of the following:", "commit abc\n\n    one"),
            MergeMessagePrefill.Split("Squashed commit of the following:\r\n\r\ncommit abc\r\n\r\n    one\r\n"));
}
