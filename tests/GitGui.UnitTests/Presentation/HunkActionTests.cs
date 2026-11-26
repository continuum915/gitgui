using GitGui.App.ViewModels;
using GitGui.Application.Changes;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Stage hunk / Unstage hunk on the diff's hunk headers.</summary>
public sealed class HunkActionTests
{
    private const string Path = "src/Limits.cs";
    private const string First = "@@ -1,3 +1,3 @@ class Limits\n a\n-b\n+B\n c\n";
    private const string Second = "@@ -10,2 +10,2 @@\n x\n-y\n+Y\n\\ No newline at end of file\n";

    private readonly Ui _ui = new();

    private async Task ShowAsync(GitFileStatus file, string diff, bool staged = false)
    {
        _ui.H.Git.DiffContent = new GitDiffContent(GitDiffKind.Text, "diff --git a/x b/x\n--- a/x\n+++ b/x\n" + diff);
        await _ui.H.OpenAAsync(file);
        if (staged)
        {
            _ui.Changes.SelectedStaged = _ui.Changes.Staged[0];
        }
        else
        {
            _ui.Changes.SelectedWorking = _ui.Changes.Working[0];
        }

        await Ui.UntilAsync(() => _ui.Diff.Lines.Count > 0);
    }

    private DiffHunkRow Hunk(int index) => _ui.Diff.Rows.OfType<DiffHunkRow>().ElementAt(index);

    [Fact]
    public async Task Staging_a_hunk_sends_its_lines_and_scrolls_to_the_hunk_now_in_its_place()
    {
        await ShowAsync(Harness.Modified(Path), First + Second);
        _ui.H.Git.OnHunk = _ =>
        {
            // Git now has the second hunk staged; only the first is left in the working tree.
            _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.File(Path, GitFileState.Modified, GitFileState.Modified));
            _ui.H.Git.DiffContent = new GitDiffContent(GitDiffKind.Text, "diff --git a/x b/x\n--- a/x\n+++ b/x\n" + First);
        };

        await _ui.Diff.Hunks.ApplyCommand.ExecuteAsync(Hunk(1));

        var call = Assert.Single(_ui.H.Git.HunkCalls);
        Assert.Equal((Path, HunkAction.Stage, 10), (call.Path, call.Action, call.OldStart));
        Assert.Equal([" x", "-y", "+Y", "\\ No newline at end of file"], call.Lines);
        Assert.Equal($"Staged a hunk of {Path}.", _ui.State.Message);
        await Ui.UntilAsync(() => _ui.Diff.ScrollTarget is not null);
        Assert.Equal("@@ -1,3 +1,3 @@", _ui.Diff.ScrollTarget!.Range);
        Assert.Equal("UNSTAGED", _ui.Diff.Header!.Side);
    }

    [Fact]
    public async Task A_staged_diff_unstages_the_hunk()
    {
        await ShowAsync(Harness.StagedModified(Path), First, staged: true);
        Assert.Equal("Unstage hunk", _ui.Diff.Hunks.Label);

        await _ui.Diff.Hunks.ApplyCommand.ExecuteAsync(Hunk(0));

        Assert.Equal(HunkAction.Unstage, Assert.Single(_ui.H.Git.HunkCalls).Action);
        Assert.Equal($"Unstaged a hunk of {Path}.", _ui.State.Message);
    }

    [Fact]
    public async Task A_hunk_that_changed_is_a_warning_and_the_diff_reloads()
    {
        await ShowAsync(Harness.Modified(Path), First);
        _ui.H.Git.HunkResult = HunkApplyResult.NotFound;
        var reads = _ui.H.Git.DiffCalls.Count;

        await _ui.Diff.Hunks.ApplyCommand.ExecuteAsync(Hunk(0));

        Assert.Equal(HunkWorkflow.ChangedMessage, _ui.State.Message);
        Assert.True(_ui.State.IsWarning);
        await Ui.UntilAsync(() => _ui.H.Git.DiffCalls.Count > reads && _ui.Diff.Lines.Count > 0);
        Assert.Null(_ui.Diff.ScrollTarget);
    }

    [Fact]
    public async Task A_file_that_cannot_be_staged_by_hunk_is_a_warning()
    {
        await ShowAsync(Harness.Modified(Path), First);
        _ui.H.Git.HunkResult = HunkApplyResult.Unsupported;

        await _ui.Diff.Hunks.ApplyCommand.ExecuteAsync(Hunk(0));

        Assert.StartsWith($"'{Path}' can only be staged or discarded as a whole file", _ui.State.Message, StringComparison.Ordinal);
        Assert.True(_ui.State.IsWarning);
    }

    [Theory]
    [InlineData(GitFileState.Unmodified, GitFileState.Untracked)]
    [InlineData(GitFileState.Unmodified, GitFileState.Deleted)]
    [InlineData(GitFileState.Added, GitFileState.Unmodified)]
    public async Task New_untracked_and_deleted_files_offer_no_hunk_action(GitFileState index, GitFileState workTree)
    {
        await _ui.H.OpenAAsync(Harness.File(Path, index, workTree));

        _ui.Changes.SelectedWorking = _ui.Changes.Working.FirstOrDefault();
        _ui.Changes.SelectedStaged ??= _ui.Changes.Staged.FirstOrDefault();

        Assert.NotNull(_ui.Diff.Header);
        Assert.False(_ui.Diff.Hunks.IsAvailable);
    }

    [Fact]
    public async Task The_workflow_refuses_a_file_that_is_no_longer_listed_and_a_discard_on_a_staged_only_file()
    {
        var snapshot = await _ui.H.OpenAAsync(Harness.StagedModified(Path));

        var gone = await _ui.H.Hunks.ApplyAsync(new HunkRequest(snapshot.Session.Id, snapshot.Revision, new GitHunkRequest("other.cs", HunkAction.Stage, 1, [])));
        var discard = await _ui.H.Hunks.ApplyAsync(new HunkRequest(snapshot.Session.Id, snapshot.Revision, new GitHunkRequest(Path, HunkAction.Discard, 1, [])));

        Assert.Equal(OperationStatus.Rejected, gone.Status);
        Assert.Equal(OperationStatus.Rejected, discard.Status);
        Assert.Empty(_ui.H.Git.HunkCalls);
        Assert.Equal(0, _ui.H.Git.BackupCalls);
    }

    private async Task<DialogViewModel> DiscardAsync(bool confirm)
    {
        var run = _ui.Diff.Hunks.DiscardCommand.ExecuteAsync(Hunk(1));
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var dialog = _ui.Overlay.Dialog!;
        dialog.Buttons.First(button => (button.Result == DialogViewModel.Confirmed) == confirm).Command.Execute(null);
        await run;
        return dialog;
    }

    [Fact]
    public async Task Discard_hunk_asks_first_then_backs_up_and_reverses_only_that_hunk()
    {
        await ShowAsync(Harness.Modified(Path), First + Second);
        Assert.True(_ui.Diff.Hunks.CanDiscard);

        var dialog = await DiscardAsync(confirm: true);

        Assert.True(dialog.IsDanger);
        Assert.Equal("Discard this hunk of Limits.cs?", dialog.Title);
        Assert.Contains("git apply --reverse", dialog.Command);
        Assert.Equal([GitStash.BackupMessage], _ui.H.Git.BackupMessages);
        var call = Assert.Single(_ui.H.Git.HunkCalls);
        Assert.Equal((HunkAction.Discard, 10), (call.Action, call.OldStart));
        Assert.Equal($"Discarded a hunk of {Path}. To get it back: git stash apply abc1234def", _ui.State.Message);
    }

    [Fact]
    public async Task Cancelling_the_confirmation_discards_nothing()
    {
        await ShowAsync(Harness.Modified(Path), First + Second);

        await DiscardAsync(confirm: false);

        Assert.Equal(0, _ui.H.Git.BackupCalls);
        Assert.Empty(_ui.H.Git.HunkCalls);
    }

    [Fact]
    public async Task No_backup_means_nothing_is_discarded()
    {
        await ShowAsync(Harness.Modified(Path), First + Second);
        _ui.H.Git.DiscardFailure = new InvalidOperationException("Nothing was discarded because a backup could not be made.");

        await DiscardAsync(confirm: true);

        Assert.Empty(_ui.H.Git.HunkCalls);
        Assert.Equal("Nothing was discarded because a backup could not be made.", _ui.State.Message);
    }

    private DiffLineViewModel Line(int hunk, string sign, string text) =>
        _ui.Diff.Lines.Single(line => ReferenceEquals(line.Hunk, Hunk(hunk)) && line.Sign == sign && line.Text == text);

    [Fact]
    public async Task Ticking_lines_stages_only_them_and_the_header_says_how_many()
    {
        await ShowAsync(Harness.Modified(Path), First + Second);
        Assert.Null(Line(0, "", "a").Mark); // context lines have no tick box

        _ui.Diff.Hunks.Toggle(Line(0, "+", "B"), extend: false);

        Assert.True(Hunk(0).Picks.HasSelection);
        Assert.Equal("Stage 1 line", Hunk(0).Picks.Label);
        await _ui.Diff.Hunks.ApplyCommand.ExecuteAsync(Hunk(0));
        Assert.Equal([2], Assert.Single(_ui.H.Git.HunkCalls).Selected);
        Assert.Equal($"Staged 1 line of {Path}.", _ui.State.Message);
    }

    [Fact]
    public async Task Shift_ticks_a_range_and_a_tick_in_another_hunk_clears_the_first()
    {
        await ShowAsync(Harness.Modified(Path), "@@ -1,4 +1,4 @@\n a\n-b\n-c\n+B\n+C\n d\n" + Second);

        _ui.Diff.Hunks.Toggle(Line(0, "-", "b"), extend: false);
        _ui.Diff.Hunks.Toggle(Line(0, "+", "C"), extend: true);

        Assert.Equal("Stage 4 lines", Hunk(0).Picks.Label);
        Assert.Equal([1, 2, 3, 4], _ui.Diff.Hunks.Picker.SelectionOf(Hunk(0)));

        _ui.Diff.Hunks.Toggle(Line(1, "+", "Y"), extend: false);

        Assert.False(Hunk(0).Picks.HasSelection);
        Assert.False(Line(0, "-", "b").Mark!.IsSelected);
        Assert.Same(Hunk(1), _ui.Diff.Hunks.Picker.Hunk);
        Assert.Null(_ui.Diff.Hunks.Picker.SelectionOf(Hunk(0)));
    }

    [Fact]
    public async Task Clicking_a_ticked_line_again_unticks_it_and_clear_unticks_all()
    {
        await ShowAsync(Harness.Modified(Path), First);
        var line = Line(0, "-", "b");

        _ui.Diff.Hunks.Toggle(line, extend: false);
        _ui.Diff.Hunks.Toggle(Line(0, "+", "B"), extend: false);
        _ui.Diff.Hunks.Toggle(line, extend: false);
        Assert.Equal("Stage 1 line", Hunk(0).Picks.Label);

        await _ui.Diff.Hunks.ClearCommand.ExecuteAsync(null);

        Assert.False(Hunk(0).Picks.HasSelection);
        Assert.Null(_ui.Diff.Hunks.Picker.Hunk);
        await _ui.Diff.Hunks.ApplyCommand.ExecuteAsync(Hunk(0));
        Assert.Null(Assert.Single(_ui.H.Git.HunkCalls).Selected); // the whole hunk again
    }

    [Fact]
    public async Task Ticked_lines_on_the_staged_side_unstage_and_a_reload_clears_them()
    {
        await ShowAsync(Harness.StagedModified(Path), First, staged: true);
        _ui.Diff.Hunks.Toggle(Line(0, "-", "b"), extend: false);
        Assert.Equal("Unstage 1 line", Hunk(0).Picks.Label);

        _ui.Diff.Show(_ui.Changes.Staged[0].Comparison);
        await Ui.UntilAsync(() => _ui.Diff.Lines.Count > 0);

        Assert.Null(_ui.Diff.Hunks.Picker.Hunk);
    }

    [Fact]
    public async Task History_diffs_cannot_tick_lines()
    {
        await _ui.H.OpenAAsync(Harness.Modified(Path));
        _ui.H.Git.DiffContent = new GitDiffContent(GitDiffKind.Text, First);
        _ui.Diff.Show(_ui.Changes.Working[0].Comparison with { Entry = null });
        await Ui.UntilAsync(() => _ui.Diff.Lines.Count > 0);

        _ui.Diff.Hunks.Toggle(_ui.Diff.Lines.First(line => line.Mark is not null), extend: false);

        Assert.Null(_ui.Diff.Hunks.Picker.Hunk);
    }

    [Fact]
    public async Task Discarding_ticked_lines_says_how_many_in_the_confirmation()
    {
        await ShowAsync(Harness.Modified(Path), First + Second);
        _ui.Diff.Hunks.Toggle(Line(1, "-", "y"), extend: false);

        var dialog = await DiscardAsync(confirm: true);

        Assert.Equal("Discard 1 line of Limits.cs?", dialog.Title);
        Assert.Equal([1], Assert.Single(_ui.H.Git.HunkCalls).Selected);
    }

    [Fact]
    public async Task The_staged_side_offers_no_discard()
    {
        await ShowAsync(Harness.StagedModified(Path), First, staged: true);

        Assert.True(_ui.Diff.Hunks.IsAvailable);
        Assert.False(_ui.Diff.Hunks.CanDiscard);
    }
}
