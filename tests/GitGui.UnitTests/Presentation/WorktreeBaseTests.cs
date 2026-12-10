using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Each worktree row says how many of its branch's commits are not in the base, or that it is merged.</summary>
public sealed class WorktreeBaseTests
{
    private const string Main = @"C:\src\ledger";
    private const string Limits = @"C:\src\ledger.limits";
    private const string Rounding = @"C:\src\ledger.rounding";
    private const string Spike = @"C:\src\ledger.spike";
    private const string Gone = @"C:\src\ledger.gone";

    private readonly Ui _ui = new();

    private FakeWorktrees Fake => _ui.H.Worktrees;

    private WorktreeListViewModel List => _ui.Worktrees;

    private WorktreeRow Row(string path) => List.Rows.Single(row => row.Path == path);

    private async Task StartAsync(string open = Main)
    {
        Fake.Arrange(Main, "main",
            FakeWorktrees.Make(Limits, "feature/limits"),
            FakeWorktrees.Make(Rounding, "fix/rounding"),
            FakeWorktrees.Make(Spike, null),
            FakeWorktrees.Make(Gone, "old", missing: true));
        foreach (var path in new[] { Main, Limits, Rounding, Spike })
        {
            _ui.H.Git.AddRepository(path, Harness.Status());
        }

        _ui.H.Git.State = new AppState(open, [open]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => List.Rows.Count == 5);
    }

    [Fact]
    public async Task A_branch_with_its_own_commits_says_how_many_are_not_in_main()
    {
        Fake.ArrangeDistances(("feature/limits", 3, 12), ("fix/rounding", 0, 0), ("main", 0, 0), ("old", 5, 0));
        await StartAsync();

        await Ui.UntilAsync(() => Row(Limits).Base is not null);
        Assert.Equal("3 not in main", Row(Limits).BaseLabel);
        Assert.False(Row(Limits).IsMerged);
        Assert.EndsWith(
            "\n3 commits on feature/limits are not in origin/main. origin/main has 12 commits feature/limits does not. As of the last fetch.",
            Row(Limits).Tooltip);
    }

    [Fact]
    public async Task A_merged_branch_shows_a_pill_instead_of_a_count()
    {
        Fake.ArrangeDistances(("feature/limits", 3, 12), ("fix/rounding", 0, 0));
        await StartAsync();

        await Ui.UntilAsync(() => Row(Rounding).IsMerged);
        Assert.Equal(string.Empty, Row(Rounding).BaseLabel);
        Assert.EndsWith("\nEverything on fix/rounding is in origin/main. As of the last fetch.", Row(Rounding).Tooltip);
    }

    [Fact]
    public async Task The_base_branch_detached_and_missing_worktrees_show_nothing()
    {
        Fake.ArrangeDistances(("feature/limits", 3, 0), ("main", 0, 0), ("old", 5, 0));
        await StartAsync();

        await Ui.UntilAsync(() => Row(Limits).Base is not null);
        foreach (var path in new[] { Main, Spike, Gone })
        {
            Assert.Null(Row(path).Base);
            Assert.False(Row(path).IsMerged);
            Assert.Equal(string.Empty, Row(path).BaseLabel);
        }

        // One call for every branch on a worktree that has files; the missing one is not asked for.
        Assert.Equal(["main", "feature/limits", "fix/rounding"], Fake.DistanceCalls.Last());
    }

    [Fact]
    public async Task The_open_worktree_row_shows_its_count_too()
    {
        Fake.ArrangeDistances(("feature/limits", 1, 0));
        await StartAsync(open: Limits);

        await Ui.UntilAsync(() => List.Open?.Base is not null);
        Assert.Equal("1 not in main", List.Open!.BaseLabel);
        Assert.StartsWith("1 commit on feature/limits is not in origin/main.", List.Open.Base!.Explanation);
    }

    [Fact]
    public async Task With_no_base_or_a_failed_read_the_rows_are_as_before()
    {
        Fake.DistanceFailure = new InvalidOperationException("boom");
        await StartAsync();
        await Ui.UntilAsync(() => Fake.DistanceCalls.Count > 0);

        Assert.All(List.Rows, row => Assert.Null(row.Base));
        Assert.DoesNotContain("boom", _ui.State.Message ?? string.Empty);
    }

    [Fact]
    public async Task A_local_base_drops_the_fetch_caveat()
    {
        Fake.Distances = new GitBaseDistances(new GitBase("refs/heads/main", "main", "main"),
            new Dictionary<string, GitBaseDistance> { ["feature/limits"] = new(2, 0) });
        await StartAsync();

        await Ui.UntilAsync(() => Row(Limits).Base is not null);
        Assert.Equal("2 commits on feature/limits are not in main.", Row(Limits).Base!.Explanation);
    }

    [Fact]
    public async Task Remove_says_the_branch_is_merged_without_changing_the_confirmation()
    {
        Fake.ArrangeDistances(("fix/rounding", 0, 4));
        await StartAsync();
        await Ui.UntilAsync(() => Row(Rounding).IsMerged);

        var dialog = await RemoveAsync(Row(Rounding));

        Assert.True(dialog.IsInfo);
        Assert.Contains(dialog.Callouts, callout => callout.Text == "Everything on fix/rounding is in origin/main.");
    }

    [Fact]
    public async Task Remove_names_the_commits_not_in_main_and_that_the_branch_keeps_them()
    {
        Fake.ArrangeDistances(("feature/limits", 2, 0));
        await StartAsync();
        await Ui.UntilAsync(() => Row(Limits).Base is not null);

        var dialog = await RemoveAsync(Row(Limits));

        Assert.True(dialog.IsInfo);
        Assert.Contains(dialog.Callouts, callout => callout.Text == "2 commits on feature/limits are not in origin/main. The branch is kept, so they are not lost.");
        Assert.Equal([(Limits, WorktreeRemoveForce.None)], Fake.RemoveCalls);
    }

    private async Task<DialogViewModel> RemoveAsync(WorktreeRow row)
    {
        var run = _ui.WorktreeActions.RemoveCommand.ExecuteAsync(row);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var dialog = _ui.Overlay.Dialog!;
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await run;
        return dialog;
    }
}
