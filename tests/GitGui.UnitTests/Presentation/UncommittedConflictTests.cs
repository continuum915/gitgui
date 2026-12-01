using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>
/// Conflicts from restoring a pull's automatic stash, with nothing in progress: the bar names both sides, offers
/// Discard all instead of Abort and the all-files choices, and offers to drop the stash once everything is resolved.
/// </summary>
public sealed class UncommittedConflictTests
{
    private const string Head = "4af672a0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";
    private const string StashId = "897e9f688ab7f91ca4ad87a4cd2e3f295f9c6f2e";
    private const string Message = "SmartGit: automatic stash on Pull.";
    private readonly Ui _ui = new();

    private OperationBarViewModel Bar => _ui.Operation;

    private static GitFileStatus Conflict(string path) =>
        Harness.File(path, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true);

    private static GitRepositoryStatus Branch(params GitFileStatus[] files) => Harness.Status(files) with
    {
        Branch = new GitRepositoryBranchStatus("master", "origin/master", 0, 21) { HeadId = Head }
    };

    private static GitRepositoryStatus Restored(params GitFileStatus[] files) => Branch(files) with
    {
        HasConflicts = true,
        Uncommitted = new GitUncommittedConflict(StashId, $"On master: {Message}", Message, IsAutostash: true, NewCommits: 10)
    };

    private async Task OpenAsync(GitRepositoryStatus status)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, status);
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Ui.UntilAsync(() => Bar.IsVisible);
    }

    private async Task MoveToAsync(GitRepositoryStatus status)
    {
        _ui.H.Git.Statuses[Harness.RepoA] = status;
        await _ui.H.Sessions.RefreshAsync();
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    [Fact]
    public async Task The_bar_says_your_edits_conflict_with_what_was_pulled_and_which_side_is_which()
    {
        await OpenAsync(Restored(Conflict("README.md"), Conflict("slice-15.md"), Harness.Modified("slice-16.md")));

        Assert.True(Bar.IsUncommitted);
        Assert.False(Bar.IsOperation);
        Assert.Equal("Your uncommitted edits conflict with 10 commits pulled from origin/master", Bar.Title);
        Assert.Equal("2 conflicts left", Bar.Detail);
        Assert.Equal("Left: pulled (origin/master · 10 new commits) · right: your edits (stash@{0})", Bar.Hint);
        Assert.False(Bar.AbortCommand.CanExecute(null));
        Assert.True(Bar.Discard.DiscardAllCommand.CanExecute(null));
        Assert.Equal(("Use pulled in all files…", "Use your edits in all files…"), (Bar.AllFiles.UseOursLabel, Bar.AllFiles.UseTheirsLabel));
    }

    [Fact]
    public async Task Using_your_edits_in_all_files_asks_then_takes_that_side_of_each_file()
    {
        await OpenAsync(Restored(Conflict("README.md"), Conflict("slice-15.md")));

        _ = Bar.AllFiles.UseTheirsCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);

        Assert.Equal("Use your edits in all 2 conflicted files?", dialog.Title);
        Assert.Equal("git checkout --theirs -- README.md slice-15.md\ngit add -- README.md slice-15.md", dialog.Command);
        Assert.Contains(dialog.Callouts, callout => callout.Text.Contains("from YOUR EDITS stash@{0}", StringComparison.Ordinal)
            && callout.Text.Contains("from PULLED origin/master · 10 new commits are left out", StringComparison.Ordinal));
        Assert.Contains(dialog.Callouts, callout => callout.Text.Contains(Message, StringComparison.Ordinal));
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.State.Message?.Contains("Used your edits in 2 files", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Discard_all_asks_with_the_untracked_tick_off_and_names_the_stash_git_kept()
    {
        await OpenAsync(Restored(Conflict("README.md"), Harness.Modified("slice-16.md"), Harness.File("notes.md", GitFileState.Untracked, GitFileState.Untracked)));

        _ = Bar.Discard.DiscardAllCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        var form = Assert.IsType<DiscardAllForm>(dialog.Body);

        Assert.Equal("Discard all changes?", dialog.Title);
        Assert.False(form.IncludeUntracked);
        Assert.Equal("git reset --hard HEAD", dialog.Command);
        Assert.Contains(dialog.Callouts, callout => callout.Text == "2 changed files go back to the last commit, staged or not. The conflicted file loses its conflict and any resolution you made.");
        Assert.Contains(dialog.Callouts, callout => callout.Text.Contains(Message, StringComparison.Ordinal));
        form.IncludeUntracked = true;
        Assert.Equal("git reset --hard HEAD\ngit clean -fd", dialog.Command);
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Git.DiscardAllCalls.Count == 1);
        Assert.True(_ui.H.Git.DiscardAllCalls[0]);
    }

    [Fact]
    public async Task Discard_all_is_refused_during_a_merge_with_a_pointer_to_abort()
    {
        await OpenAsync(Branch(Conflict("a.txt")) with
        {
            InProgressOperation = GitOperationKind.Merge,
            Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "feature" }
        });

        Assert.False(Bar.Discard.DiscardAllCommand.CanExecute(null));
        Assert.Equal("A merge is in progress. Abort it from the bar above instead; that puts the files back and ends it.", Bar.Discard.AllHint);
    }

    [Fact]
    public async Task Resolving_the_last_conflict_offers_to_drop_the_stash_and_keep_hides_it()
    {
        await OpenAsync(Restored(Conflict("README.md")));

        await MoveToAsync(Branch(Harness.StagedModified("README.md")));
        await Ui.UntilAsync(() => Bar.IsKept);

        Assert.Equal("Conflicts resolved · your edits are back in the working tree", Bar.Title);
        Assert.Equal($"Git kept the stash '{Message}' as a copy. Drop it once you have what you need.", Bar.Hint);
        Assert.True(Bar.DropKeptCommand.CanExecute(null));
        Bar.KeepStashCommand.Execute(null);
        Assert.False(Bar.IsVisible);
    }

    [Fact]
    public async Task Dropping_the_kept_stash_asks_with_the_way_back_then_drops_it()
    {
        _ui.H.Stash.Stashes.Add(new GitStash(0, StashId, $"On master: {Message}", [], DateTimeOffset.UnixEpoch) { Branch = "master", Message = Message });
        await OpenAsync(Restored(Conflict("README.md")));
        await MoveToAsync(Branch(Harness.StagedModified("README.md")));
        await Ui.UntilAsync(() => Bar.IsKept);

        _ = Bar.DropKeptCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is DialogViewModel);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);

        Assert.Equal("git stash drop stash@{0}", dialog.Command);
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Stash.Stashes.Count == 0);
        await Ui.UntilAsync(() => !Bar.IsVisible);
    }

    [Fact]
    public async Task Discarding_everything_does_not_offer_to_drop_the_stash()
    {
        await OpenAsync(Restored(Conflict("README.md")));

        await MoveToAsync(Branch(Harness.File("notes.md", GitFileState.Untracked, GitFileState.Untracked)));
        await Task.Delay(20);

        Assert.False(Bar.IsKept);
        Assert.False(Bar.IsVisible);
    }
}
