using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Remove worktree from the sidebar row's hover trash.</summary>
public sealed class RemoveWorktreeTests
{
    private const string Rounding = @"C:\src\ledger-service.rounding";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync(Action<GitGui.UnitTests.Support.FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.Worktrees.Rows.Count == 3);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaFact]
    public async Task A_clean_worktree_is_removed_after_a_plain_confirmation()
    {
        using var ui = await StartAsync();

        await ui.HoverAsync(ui.Find<Button>("Worktree rounding"));
        await ui.ClickAsync("Remove worktree rounding");
        Assert.Equal("Remove worktree rounding?", ui.Find<TextBlock>("Dialog title").Text);
        await ui.ClickAsync("Remove");

        await ui.UntilAsync(() => ui.Ui.Worktrees.Rows.Count == 2);
        Assert.Equal([(Rounding, WorktreeRemoveForce.None)], ui.Git.Worktrees.RemoveCalls);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Uncommitted_files_make_it_a_danger_confirmation(string theme)
    {
        using var ui = await StartAsync(git => git.Worktrees.Counts[Rounding] = new GitChangeCount(2, 1));

        await ui.HoverAsync(ui.Find<Button>("Worktree rounding"));
        await ui.ClickAsync("Remove worktree rounding");
        await ui.SettleAsync();
        ui.Render("remove-worktree-dirty", Theme(theme));
        BindingErrors.AssertNone();
        await ui.ClickAsync("Remove anyway");

        await ui.UntilAsync(() => ui.Git.Worktrees.RemoveCalls.Count == 1);
        Assert.Equal((Rounding, WorktreeRemoveForce.Changes), ui.Git.Worktrees.RemoveCalls[0]);
    }

    [AvaloniaFact]
    public async Task Removing_the_open_worktree_moves_the_window_to_the_main_one()
    {
        using var ui = await StartAsync(git => git.AddRepository(@"C:\src\ledger-service", SampleRepository.Status()));

        await ui.HoverAsync(ui.Find<Button>("Open worktree"));
        await ui.ClickAsync("Remove the open worktree");
        Assert.Contains(ui.Ui.Overlay.Dialog!.Callouts, callout => callout.Text.StartsWith("This is the open worktree.", StringComparison.Ordinal));
        await ui.ClickAsync("Remove");

        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == @"C:\src\ledger-service");
        Assert.Equal([(SampleRepository.Root, WorktreeRemoveForce.None)], ui.Git.Worktrees.RemoveCalls);
    }
}
