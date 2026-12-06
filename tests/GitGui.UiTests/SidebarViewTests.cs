using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The sidebar's worktrees, branches and remotes.</summary>
public sealed class SidebarViewTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.AddRepository(@"C:\src\ledger-service.rounding", SampleRepository.Status());
        });
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 4 && ui.Ui.Changes.Staged.Count > 0);
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_sidebar_lists_worktrees_branches_and_remotes(string theme)
    {
        using var ui = await StartAsync();

        Assert.True(ui.Find<Button>("Worktree rounding").IsEffectivelyVisible); // ledger-service.rounding, under the clone ledger-service
        Assert.True(ui.Find<Button>("Worktree ledger-service").IsEffectivelyVisible); // the main worktree
        Assert.True(ui.Find<Button>("Remote origin").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("origin/main").IsEffectivelyVisible);
        Assert.True(ui.Find<TextBlock>("Uncommitted files").IsEffectivelyVisible);
        ui.Render("sidebar", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Clicking_a_free_branch_switches_to_it()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Branch spike/audit-trail");
        await ui.UntilAsync(() => ui.Git.SwitchCalls.Count == 1);

        Assert.Equal("spike/audit-trail", ui.Git.SwitchCalls[0]);
    }

    [AvaloniaFact]
    public async Task Clicking_a_branch_held_by_another_worktree_opens_that_worktree()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Branch fix/rounding");
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == @"C:\src\ledger-service.rounding");

        Assert.Empty(ui.Git.SwitchCalls);
    }

    [AvaloniaFact]
    public async Task Hovering_a_branch_offers_delete_which_asks_in_a_dialog_first()
    {
        using var ui = await StartAsync();

        await ui.HoverAsync(ui.Find<Button>("Branch spike/audit-trail"));
        await ui.ClickAsync("Delete branch spike/audit-trail");
        Assert.True(ui.Ui.Overlay.IsOpen);
        Assert.Equal("Delete branch spike/audit-trail?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Empty(ui.Git.DeleteCalls);
        ui.Render("delete-branch-dialog", ThemeVariant.Dark);

        await ui.ClickAsync("Delete branch");
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 3);
        Assert.Equal(["spike/audit-trail"], ui.Git.DeleteCalls);
    }

    [AvaloniaFact]
    public async Task The_sidebar_scrollbar_is_always_full_width_and_sits_beside_the_rows()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 420); // short, so the sidebar scrolls
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 4);

        var row = ui.Find<Button>("Branch spike/audit-trail");
        var bar = row.FindAncestorOfType<ScrollViewer>()!.GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Name == "PART_VerticalScrollBar");
        Assert.True(bar.IsEffectivelyVisible);
        Assert.True(bar.IsExpanded); // full width without hovering it first

        await ui.HoverAsync(row);
        var delete = ui.Find<Button>("Delete branch spike/audit-trail");
        var barLeft = bar.TranslatePoint(default, ui.Window)!.Value.X;
        var deleteRight = delete.TranslatePoint(new Point(delete.Bounds.Width, 0), ui.Window)!.Value.X;
        Assert.True(deleteRight <= barLeft, $"the row's last button ends at {deleteRight}, under the scrollbar at {barLeft}");
    }

    [AvaloniaFact]
    public async Task Every_scroller_in_the_window_keeps_its_scrollbars_full_width()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 420);
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 4);

        var scrollers = ui.Window.GetVisualDescendants().OfType<ScrollViewer>().ToList();
        Assert.True(scrollers.Count > 1);
        Assert.All(scrollers, s => Assert.False(s.AllowAutoHide, $"{s.Name ?? s.Parent?.GetType().Name} auto-hides its scrollbars"));
    }

    [AvaloniaFact]
    public async Task Remotes_collapse_and_the_sidebar_hides_with_ctrl_b()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Remote origin");
        Assert.Empty(ui.FindAll<Button>("origin/main"));

        await ui.PressAsync(Avalonia.Input.Key.B, Avalonia.Input.RawInputModifiers.Control);
        Assert.False(ui.Ui.Sidebar.IsVisible);
        await ui.UntilAsync(() => ui.Git.SavedStates.Count > 0 && ui.Git.SavedStates[^1].SidebarHidden);
    }
}
