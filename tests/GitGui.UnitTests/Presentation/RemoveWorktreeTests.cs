using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Remove worktree, with the confirmation its state calls for.</summary>
public sealed class RemoveWorktreeTests
{
    private const string Main = @"C:\src\ledger";
    private const string Limits = @"C:\src\ledger.limits";
    private const string Usb = @"E:\ledger-usb";
    private const string Gone = @"C:\src\ledger.gone";

    private readonly Ui _ui = new();

    private FakeWorktrees Fake => _ui.H.Worktrees;

    private WorktreeRow Row(string path) => _ui.Worktrees.Rows.Single(row => row.Path == path);

    private async Task StartAsync(string open = Main)
    {
        Fake.Arrange(Main, "main",
            FakeWorktrees.Make(Limits, "feature/limits"),
            FakeWorktrees.Make(Usb, null, locked: true, lockReason: "on a USB drive"),
            FakeWorktrees.Make(Gone, "old", missing: true));
        foreach (var path in new[] { Main, Limits, Usb })
        {
            _ui.H.Git.AddRepository(path, Harness.Status());
        }

        _ui.H.Git.State = new AppState(open, [open]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Worktrees.Rows.Count == 4);
    }

    private async Task<DialogViewModel> OpenDialogAsync(WorktreeRow row, Func<Task>? whileOpen = null)
    {
        var run = _ui.WorktreeActions.RemoveCommand.ExecuteAsync(row);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var dialog = _ui.Overlay.Dialog!;
        if (whileOpen is not null)
        {
            await whileOpen();
        }

        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await run;
        return dialog;
    }

    [Fact]
    public async Task A_clean_worktree_gets_a_plain_confirmation_and_keeps_its_branch()
    {
        await StartAsync();

        var dialog = await OpenDialogAsync(Row(Limits));

        Assert.Equal("Remove worktree limits?", dialog.Title);
        Assert.True(dialog.IsInfo);
        Assert.Contains("Branch feature/limits is kept.", dialog.Subtitle);
        Assert.Equal($"git worktree remove -- {Limits}", dialog.Command);
        Assert.Equal([(Limits, WorktreeRemoveForce.None)], Fake.RemoveCalls);
        Assert.Equal("Removed worktree ledger.limits · branch feature/limits is kept", _ui.State.Message);
        await Ui.UntilAsync(() => _ui.Worktrees.Rows.Count == 3);
    }

    [Fact]
    public async Task Changes_make_it_a_danger_confirmation_that_counts_them_and_forces()
    {
        await StartAsync();
        Fake.Counts[Limits] = new GitChangeCount(3, 1);

        var dialog = await OpenDialogAsync(Row(Limits));

        Assert.True(dialog.IsDanger);
        Assert.Contains(dialog.Callouts, callout => callout.Text.StartsWith("3 changed files and 1 untracked file in", StringComparison.Ordinal));
        Assert.Equal($"git worktree remove --force -- {Limits}", dialog.Command);
        Assert.Equal("Remove anyway", dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Label);
        Assert.Equal([(Limits, WorktreeRemoveForce.Changes)], Fake.RemoveCalls);
    }

    [Fact]
    public async Task A_locked_worktree_names_the_reason_and_uses_the_strongest_force()
    {
        await StartAsync();

        var dialog = await OpenDialogAsync(Row(Usb));

        Assert.True(dialog.IsDanger);
        Assert.Contains(dialog.Callouts, callout => callout.Text.StartsWith("It is locked (on a USB drive).", StringComparison.Ordinal));
        Assert.Equal("Unlock and remove", dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Label);
        Assert.Equal([(Usb, WorktreeRemoveForce.Locked)], Fake.RemoveCalls);
    }

    [Fact]
    public async Task A_missing_worktree_is_forgotten()
    {
        await StartAsync();

        var dialog = await OpenDialogAsync(Row(Gone));

        Assert.Equal("Forget worktree gone?", dialog.Title);
        Assert.Contains("no longer exists", dialog.Subtitle);
        Assert.Equal([(Gone, WorktreeRemoveForce.None)], Fake.RemoveCalls);
    }

    [Fact]
    public async Task The_open_worktree_says_the_window_moves_to_the_main_one_and_does()
    {
        await StartAsync(open: Limits);
        Assert.True(Row(Limits).IsOpen);

        var dialog = await OpenDialogAsync(Row(Limits));

        Assert.Equal("This is the open worktree. The window switches to the main worktree first.", dialog.Callouts[0].Text);
        Assert.Equal(Main, _ui.Bar.ActiveRoot);
        Assert.Equal([(Limits, WorktreeRemoveForce.None)], Fake.RemoveCalls);
    }

    [Fact]
    public async Task The_main_worktree_offers_no_remove_and_the_palette_lists_the_others()
    {
        await StartAsync();

        Assert.False(_ui.WorktreeActions.RemoveCommand.CanExecute(Row(Main)));
        var labels = PaletteSources.Worktrees(_ui.Worktrees, _ui.Compare.Sides).Select(item => item.Label)
            .Where(label => !label.StartsWith("Open ", StringComparison.Ordinal) && !label.StartsWith("Compare ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["Remove worktree: gone", "Remove worktree: ledger-usb", "Remove worktree: limits", "Clean up missing worktrees"], labels);
    }
}
