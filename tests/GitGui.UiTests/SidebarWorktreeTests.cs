using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The repository list shows every worktree of the open clone, from Git, with its state and actions.</summary>
public sealed class SidebarWorktreeTests
{
    private const string Spike = @"C:\src\ledger-service.spike";
    private const string Usb = @"E:\ledger-service-usb";
    private const string Gone = @"C:\src\ledger-service.audit";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.Worktrees.Worktrees.AddRange([
                FakeWorktrees.Make(Spike, null),
                FakeWorktrees.Make(Usb, "release/2.4", locked: true, lockReason: "on a USB drive"),
                FakeWorktrees.Make(Gone, "audit-log", missing: true)]);
            git.Worktrees.Counts[@"C:\src\ledger-service.rounding"] = new GitGui.Domain.Git.GitChangeCount(2, 0);
            git.AddRepository(Spike, SampleRepository.Status());
            git.Worktrees.ArrangeDistances((SampleRepository.Branch, 3, 2), ("fix/rounding", 0, 1), ("release/2.4", 14, 0));
        }, repositoryList: true);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.Worktrees.Rows.Count == 6);
        await ui.UntilAsync(() => ui.Ui.Worktrees.Rows.Any(row => row.HasChanges) && ui.Ui.Worktrees.Rows.Any(row => row.IsMerged));
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        await ui.UnfoldOpenCloneAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Detached_locked_and_missing_worktrees_are_listed_with_pills(string theme)
    {
        using var ui = await StartAsync();

        Assert.True(ui.Find<Button>("Worktree spike in the list").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("Worktree ledger-service-usb in the list").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("Worktree audit in the list").IsEffectivelyVisible);
        Assert.Equal("ledger-service", ui.Find<TextBlock>("Clone name").Text);
        Assert.Equal("3 not in main", ui.Ui.Worktrees.Open!.BaseLabel);
        Assert.True(ui.Ui.Worktrees.Rows.Single(row => row.Name == "rounding").IsMerged);
        Assert.Equal("14 not in main", ui.Ui.Worktrees.Rows.Single(row => row.Name == "ledger-service-usb").BaseLabel);
        ui.Render("repository-list-worktrees", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Clicking_a_worktree_opens_it()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Worktree spike in the list");

        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == Spike);
    }

    [AvaloniaFact]
    public async Task Clean_up_confirms_then_prunes()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync(ui.Find<Button>("Repository ledger-service"), Avalonia.Input.RawInputModifiers.None, Avalonia.Input.MouseButton.Right);
        await ui.ChooseAsync("Clean up missing worktrees");
        Assert.Equal("Clean up missing worktrees?", ui.Find<TextBlock>("Dialog title").Text);
        await ui.ClickAsync("Clean up");

        await ui.UntilAsync(() => ui.Git.Worktrees.PruneCalls == 1 && !ui.Ui.Worktrees.HasMissing);
    }
}
