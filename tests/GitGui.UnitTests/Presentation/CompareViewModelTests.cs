using GitGui.App.ViewModels;
using GitGui.Application.Compare;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The Compare mode's sides, reads, views, markers and diff routing over a scripted compare service.</summary>
public sealed class CompareViewModelTests
{
    private const string Other = @"C:\repos\a.other";
    private readonly Ui _ui = new();

    private CompareViewModel Compare => _ui.Compare;

    private FakeCompare Fake => _ui.H.Compare;

    private static string Tree(string key) => $"tree:{key}";

    private async Task OpenAsync(params GitFileStatus[] files)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(files));
        _ui.H.Worktrees.Arrange(Harness.RepoA, "main", FakeWorktrees.Make(Other, "feature/other"), FakeWorktrees.Make(@"C:\repos\gone", "gone", missing: true));
        _ui.H.Git.Branches.Add(new GitBranch("main", "refs/heads/main", "aaa") { IsCurrent = true });
        _ui.H.Git.Branches.Add(new GitBranch("origin/main", "refs/remotes/origin/main", "bbb") { IsRemote = true, Remote = "origin" });
        Fake.Lists[(Tree(Harness.RepoA), Tree(Other))] = FakeCompare.Files(FakeCompare.File("both.txt"), FakeCompare.File("clash.txt"), FakeCompare.File("only-b.txt", GitFileState.Added));
        Fake.Lists[("base", Tree(Harness.RepoA))] = FakeCompare.Files(FakeCompare.File("both.txt"), FakeCompare.File("clash.txt"));
        Fake.Lists[("base", Tree(Other))] = FakeCompare.Files(FakeCompare.File("both.txt"), FakeCompare.File("clash.txt"), FakeCompare.File("only-b.txt", GitFileState.Added));
        Fake.Conflicts = new CompareConflicts(CompareConflictCheck.Done, ["clash.txt"]);
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    private async Task ShowCompareAsync()
    {
        _ui.Workspace.ShowCompareCommand.Execute(null);
        await Ui.UntilAsync(() => !Compare.IsLoading && Compare.Sides.A.HasSide);
    }

    private async Task ChooseOtherAsync()
    {
        Compare.Sides.B.ChooseCommand.Execute(Compare.Sides.B.Worktrees.Single(option => option.Spec.Value == Other));
        await Ui.UntilAsync(() => Compare.Files.Count > 0);
    }

    [Fact]
    public async Task Opening_compare_puts_the_open_worktree_on_A_and_asks_for_B_without_reading()
    {
        await OpenAsync();

        await ShowCompareAsync();

        Assert.True(_ui.Workspace.IsCompare);
        Assert.False(_ui.Workspace.IsChanges);
        Assert.Equal(Harness.RepoA, Compare.Sides.A.Selected?.Spec.Value);
        Assert.Equal("open worktree", Compare.Sides.A.Selected?.Detail);
        Assert.Equal(CompareText.ChooseB, Compare.Message);
        Assert.Empty(Fake.SnapshotCalls);
        Assert.Same(MainPaneMessage.SelectCompareFile, _ui.Workspace.MainContent);
        Assert.DoesNotContain(Compare.Sides.B.Worktrees, option => option.Spec.Value.Contains("gone", StringComparison.Ordinal));
        Assert.Equal(["main", "origin/main"], Compare.Sides.B.Branches.Select(option => option.Title));
    }

    [Fact]
    public async Task Choosing_B_reads_both_sides_with_uncommitted_changes_and_marks_both_changed_and_conflicting_files()
    {
        await OpenAsync();
        await ShowCompareAsync();

        await ChooseOtherAsync();

        Assert.Equal([(Harness.RepoA, true), (Other, true)], Fake.SnapshotCalls);
        Assert.Equal(["both.txt", "clash.txt", "only-b.txt"], Compare.Files.Select(row => row.File.Path));
        Assert.Equal(("both", false), (Compare.Files[0].Marker, Compare.Files[0].IsConflict));
        Assert.Equal(("conflict", "Would conflict when merged"), (Compare.Files[1].Marker, Compare.Files[1].MarkerTooltip));
        Assert.False(Compare.Files[2].HasMarker);
        Assert.Equal("Forked at base · A has 1 commit, B has 1", Compare.Summary.Text);
        Assert.Equal("1 file would conflict", Compare.Summary.Conflicts);
        Assert.True(Compare.Summary.HasConflicts);
        Assert.StartsWith("Read at ", Compare.ReadAt, StringComparison.Ordinal);
        Assert.Null(Compare.Message);
    }

    [Fact]
    public async Task The_first_file_drives_the_diff_read_only_with_the_comparison_as_its_pill()
    {
        await OpenAsync();
        await ShowCompareAsync();
        await ChooseOtherAsync();

        await Ui.UntilAsync(() => _ui.Diff.Lines.Count > 0);

        Assert.Same(_ui.Diff, _ui.Workspace.MainContent);
        Assert.Equal("both.txt", _ui.Diff.Header?.Name);
        Assert.Equal("a ↔ a.other", _ui.Diff.Header?.Side);
        Assert.False(_ui.Diff.Header?.HasToggle);
        Assert.Equal((Tree(Harness.RepoA), Tree(Other), "both.txt"), Fake.DiffCalls[^1]);
    }

    [Fact]
    public async Task Switching_views_uses_the_lists_already_read_and_keeps_the_selected_file()
    {
        await OpenAsync();
        await ShowCompareAsync();
        await ChooseOtherAsync();
        Compare.SelectedFile = Compare.Files[1];
        var reads = Fake.SnapshotCalls.Count;

        Compare.ShowASinceBaseCommand.Execute(null);

        Assert.True(Compare.IsASinceBase);
        Assert.Equal(["both.txt", "clash.txt"], Compare.Files.Select(row => row.File.Path));
        Assert.Equal("clash.txt", Compare.SelectedFile?.File.Path);
        Assert.Equal(reads, Fake.SnapshotCalls.Count);
        await Ui.UntilAsync(() => Fake.DiffCalls.Count > 0 && Fake.DiffCalls[^1] == ("base", Tree(Harness.RepoA), "clash.txt"));

        Compare.ShowBSinceBaseCommand.Execute(null);
        Assert.Equal(3, Compare.Files.Count);
    }

    [Fact]
    public async Task Without_a_common_base_the_since_base_views_are_disabled_and_there_is_no_conflict_line()
    {
        Fake.Base = null;
        await OpenAsync();
        await ShowCompareAsync();

        await ChooseOtherAsync();

        Assert.Equal("No common history", Compare.Summary.Text);
        Assert.Null(Compare.Summary.Conflicts);
        Assert.False(Compare.HasBase);
        Assert.False(Compare.ShowASinceBaseCommand.CanExecute(null));
        Assert.True(Compare.IsAB);
    }

    [Fact]
    public async Task Unticking_uncommitted_reads_head_and_the_toggle_hides_when_both_sides_are_branches()
    {
        await OpenAsync();
        await ShowCompareAsync();
        await ChooseOtherAsync();
        Assert.True(Compare.Sides.ShowsUncommittedToggle);

        Compare.Sides.IncludeUncommitted = false;
        await Ui.UntilAsync(() => Fake.SnapshotCalls.Count == 4);

        Assert.Equal([(Harness.RepoA, false), (Other, false)], Fake.SnapshotCalls.Skip(2));
        Compare.Sides.A.ChooseCommand.Execute(Compare.Sides.A.Branches.Single(option => option.Title == "origin/main"));
        Compare.Sides.B.ChooseCommand.Execute(Compare.Sides.B.Branches.Single(option => option.Title == "main"));
        Assert.False(Compare.Sides.ShowsUncommittedToggle);
    }

    [Fact]
    public async Task Uncommitted_counts_and_a_paused_operation_are_shown_per_side()
    {
        Fake.Uncommitted[Other] = new CompareSide(Tree(Other), $"head:{Other}", 4) { Operation = GitOperationKind.Rebase };
        await OpenAsync();
        await ShowCompareAsync();

        await ChooseOtherAsync();

        Assert.Equal(string.Empty, Compare.Summary.UncommittedA);
        Assert.Equal("+ 4 uncommitted", Compare.Summary.UncommittedB);
        Assert.Equal("a.other is in the middle of a rebase", Compare.Summary.Operations);
    }

    [Fact]
    public async Task The_same_side_twice_reads_nothing_and_says_so()
    {
        await OpenAsync();
        await ShowCompareAsync();

        Compare.Sides.B.ChooseCommand.Execute(Compare.Sides.B.Worktrees[0]);
        await Ui.UntilAsync(() => Compare.Message == CompareText.Same);

        Assert.Empty(Fake.SnapshotCalls);
        Assert.Empty(Compare.Files);
    }

    [Fact]
    public async Task Identical_sides_say_so_and_a_failed_read_shows_the_reason()
    {
        await OpenAsync();
        Fake.Lists.Clear();
        await ShowCompareAsync();
        Compare.Sides.B.ChooseCommand.Execute(Compare.Sides.B.Branches[0]);
        await Ui.UntilAsync(() => Compare.Message == "A and B are identical");

        Fake.Failure = new GitCommandException("The folder C:\\repos\\a is gone.", new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
        Compare.Sides.SwapCommand.Execute(null);

        await Ui.UntilAsync(() => Compare.Message == @"Could not compare: The folder C:\repos\a is gone.");
        Assert.Empty(Compare.Files);
    }

    [Fact]
    public async Task Swap_exchanges_the_sides_and_reads_again()
    {
        await OpenAsync();
        await ShowCompareAsync();
        await ChooseOtherAsync();

        Compare.Sides.SwapCommand.Execute(null);
        await Ui.UntilAsync(() => Fake.SnapshotCalls.Count == 4);

        Assert.Equal(Other, Compare.Sides.A.Selected?.Spec.Value);
        Assert.Equal(Harness.RepoA, Compare.Sides.B.Selected?.Spec.Value);
        Assert.Equal([(Other, true), (Harness.RepoA, true)], Fake.SnapshotCalls.Skip(2));
    }

    [Fact]
    public async Task A_newer_read_wins_and_cancel_stops_the_current_one()
    {
        await OpenAsync();
        await ShowCompareAsync();
        var release = new TaskCompletionSource();
        Fake.SnapshotHook = token => release.Task.WaitAsync(token);
        Compare.Sides.B.ChooseCommand.Execute(Compare.Sides.B.Worktrees.Single(option => option.Spec.Value == Other));
        await Ui.UntilAsync(() => Compare.IsLoading && Fake.SnapshotCalls.Count == 1);

        Compare.CancelCommand.Execute(null);
        await Ui.UntilAsync(() => !Compare.IsLoading);

        Assert.Empty(Compare.Files);
        Fake.SnapshotHook = null;
        Compare.Sides.IncludeUncommitted = false;
        await Ui.UntilAsync(() => Compare.Files.Count == 3);
        release.SetResult();
    }

    [Fact]
    public async Task Leaving_compare_hands_the_diff_back_to_changes_and_B_is_kept_for_next_time()
    {
        await OpenAsync(Harness.Modified("work.txt"));
        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];
        await Ui.UntilAsync(() => _ui.Diff.Title.Contains("work.txt", StringComparison.Ordinal));
        await ShowCompareAsync();
        await ChooseOtherAsync();
        await Ui.UntilAsync(() => _ui.Diff.Title.Contains("both.txt", StringComparison.Ordinal));

        _ui.Workspace.ShowChangesCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Diff.Title.Contains("work.txt", StringComparison.Ordinal));
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        _ui.Workspace.ShowCompareCommand.Execute(null);

        Assert.False(_ui.History.IsActive);
        Assert.Equal(Other, Compare.Sides.B.Selected?.Spec.Value);
        await Ui.UntilAsync(() => _ui.Diff.Title.Contains("both.txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refresh_while_compare_is_shown_reads_again_and_another_repository_forgets_B()
    {
        await OpenAsync();
        await ShowCompareAsync();
        await ChooseOtherAsync();

        _ui.Bar.RefreshCommand.Execute(null); // nothing changed in the open worktree: no new snapshot, but B may have changed
        await Ui.UntilAsync(() => Fake.SnapshotCalls.Count == 4);

        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status());
        _ui.H.Worktrees.Arrange(Harness.RepoB, "main");
        await _ui.H.Sessions.OpenAsync(Harness.RepoB);
        await Ui.UntilAsync(() => Compare.Message == CompareText.ChooseB);
        Assert.Equal(Harness.RepoB, Compare.Sides.A.Selected?.Spec.Value);
        Assert.Null(Compare.Sides.B.Selected);
    }

    [Fact]
    public async Task The_workflow_drops_a_read_for_a_session_that_is_no_longer_open()
    {
        await OpenAsync();
        var stale = new CompareRequest(Guid.NewGuid(), CompareSideSpec.Worktree(Harness.RepoA), CompareSideSpec.Worktree(Other), true);

        var read = await _ui.H.Compares.ReadAsync(stale);
        var diff = await _ui.H.Compares.LoadFileDiffAsync(new CompareFileRequest(Guid.NewGuid(), "a", "b", FakeCompare.File("x")));

        Assert.Equal(CompareReadStatus.Obsolete, read.Status);
        Assert.Equal(GitGui.Application.Diff.DiffStatus.Obsolete, diff.Status);
        Assert.Empty(Fake.SnapshotCalls);
    }

    [Fact]
    public void The_compare_width_has_its_own_limits_and_old_files_get_the_default()
    {
        var panes = _ui.Workspace.Panes;
        panes.Apply(new PaneWidths(230, 330, 520));
        Assert.Equal((360d, PaneLayoutViewModel.CompareLimits), panes.Middle(WorkspaceMode.Compare));

        var widths = panes.Remember(null, 1000, WorkspaceMode.Compare);

        Assert.Equal(560, widths.Compare);
        Assert.Equal((330d, 520d), (widths.Changes, widths.History));
    }
}
