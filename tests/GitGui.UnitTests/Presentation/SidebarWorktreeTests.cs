using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The sidebar's WORKTREES section comes from Git.</summary>
public sealed class SidebarWorktreeTests
{
    private const string Main = @"C:\src\ledger";
    private const string Limits = @"C:\src\ledger.limits";
    private const string Detached = @"C:\src\ledger.spike";
    private const string Usb = @"E:\ledger-usb";
    private const string Gone = @"C:\src\ledger.gone";

    private readonly Ui _ui = new();

    private FakeWorktrees Fake => _ui.H.Worktrees;

    private WorktreeListViewModel List => _ui.Worktrees;

    private WorktreeRow Row(string path) => List.Rows.Single(row => row.Path == path);

    private async Task StartAsync()
    {
        Fake.Arrange(Main, "main",
            FakeWorktrees.Make(Limits, "feature/limits"),
            FakeWorktrees.Make(Detached, null),
            FakeWorktrees.Make(Usb, "release", locked: true, lockReason: "on a USB drive"),
            FakeWorktrees.Make(Gone, "old", missing: true));
        Fake.Counts[Limits] = new GitChangeCount(2, 1);
        foreach (var path in new[] { Main, Limits, Detached, Usb })
        {
            _ui.H.Git.AddRepository(path, Harness.Status());
        }

        _ui.H.Git.State = new AppState(Limits, [Limits]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => List.Rows.Count == 5);
    }

    [Fact]
    public async Task Every_worktree_of_the_clone_is_listed_main_first_with_pills()
    {
        await StartAsync();

        Assert.Equal([Main, Gone, Usb, Limits, Detached], List.Rows.Select(row => row.Path)); // main, then by the name shown
        Assert.Equal("ledger", List.CloneName);
        Assert.Equal(5, List.Count);
        Assert.Equal("ledger", Row(Main).Name);
        Assert.Equal("limits", Row(Limits).Name); // shortened under the clone
        Assert.Equal("ledger-usb", Row(Usb).Name);
        Assert.True(Row(Main).IsMain);
        Assert.False(Row(Main).CanRemove);
        Assert.Equal("detached at 1234567", Row(Detached).BranchText);
        Assert.True(Row(Usb).IsLocked);
        Assert.Contains("Locked: on a USB drive", Row(Usb).Tooltip);
        Assert.True(Row(Gone).IsMissing);
        Assert.Same(Row(Limits), List.Open);
        Assert.DoesNotContain(Row(Limits), List.Others);
    }

    [Fact]
    public async Task Change_counts_are_read_for_the_other_worktrees()
    {
        Fake.Counts[Detached] = new GitChangeCount(0, 3);
        await StartAsync();

        await Ui.UntilAsync(() => Row(Detached).HasChanges);
        Assert.Equal("●3", Row(Detached).ChangeText);
        Assert.False(Row(Main).HasChanges);
        Assert.False(Row(Limits).HasChanges); // the open one's count comes from its own snapshot
    }

    [Fact]
    public async Task Clicking_a_worktree_opens_it_in_this_window()
    {
        await StartAsync();

        await List.OpenCommand.ExecuteAsync(Row(Detached));

        Assert.Equal(Detached, _ui.Bar.ActiveRoot);
        await Ui.UntilAsync(() => List.Open?.Path == Detached);
    }

    [Fact]
    public async Task Clean_up_lists_the_missing_worktrees_and_prunes_after_confirming()
    {
        await StartAsync();
        Assert.True(List.HasMissing);
        Assert.Equal("Clean up (1)", List.CleanUpLabel);

        var run = List.OpenCommand.ExecuteAsync(Row(Gone)); // clicking a missing one offers the same clean up
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.Equal("git worktree prune", dialog.Command);
        Assert.Contains(dialog.Callouts, callout => callout.Text == Gone);
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await run;

        Assert.Equal(1, Fake.PruneCalls);
        await Ui.UntilAsync(() => !List.HasMissing);
        Assert.Equal("Cleaned up 1 missing worktree", _ui.State.Message);
    }
}
