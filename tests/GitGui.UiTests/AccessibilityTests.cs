using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Every icon-only button is named for assistive technology, and toggles expose their state.</summary>
public sealed class AccessibilityTests
{
    // Buttons (including toggles) whose only content is an icon, and which have no automation name.
    private static string[] UnnamedIconButtons(UiDriver ui) =>
        ui.Window.GetVisualDescendants()
            .Concat(ui.Window.GetVisualDescendants().OfType<Popup>().Where(p => p.IsOpen && p.Child is not null).SelectMany(p => p.Child!.GetVisualDescendants()))
            .OfType<Button>()
            .Where(button => button.IsEffectivelyVisible)
            .Where(button => string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)))
            .Where(button => !button.GetVisualDescendants().OfType<TextBlock>().Any(text => !string.IsNullOrWhiteSpace(text.Text) || text.Inlines?.Count > 0))
            .Select(button => $"{button.GetType().Name} in {button.GetVisualAncestors().OfType<UserControl>().FirstOrDefault()?.GetType().Name} tip='{ToolTip.GetTip(button)}'")
            .Distinct()
            .ToArray();

    [AvaloniaFact]
    public async Task Every_visible_icon_only_button_has_a_name_in_every_main_state()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, repositoryList: true);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.SidebarLists.Branches.Count > 0);
        var problems = new List<string>();

        // Changes with a selected row (its hover actions show) and a hovered sidebar branch and remote branch.
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading);
        await ui.HoverAsync(ui.Find<Button>("Branch spike/audit-trail"));
        problems.AddRange(UnnamedIconButtons(ui));
        await ui.HoverAsync(ui.Find<Button>("origin/main"));
        problems.AddRange(UnnamedIconButtons(ui));
        await ui.UnfoldOpenCloneAsync();
        await ui.HoverAsync(ui.Find<Button>("Worktree rounding in the list"));
        problems.AddRange(UnnamedIconButtons(ui));
        await ui.HoverAsync(ui.Find<Button>("Repository ledger-service"));
        problems.AddRange(UnnamedIconButtons(ui));

        // History with a commit open, and the two pickers.
        await ui.ClickAsync("Show history");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);
        ui.Ui.History.SelectedCommit = ui.Ui.History.Commits[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        problems.AddRange(UnnamedIconButtons(ui));
        await ui.ClickAsync("Branches");
        problems.AddRange(UnnamedIconButtons(ui));
        await ui.PressAsync(Key.Escape);

        // The plan editor from History.
        await ui.ClickAsync("Edit branch commits");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: GitGui.App.ViewModels.RebasePlanForm { IsLoading: false } });
        await ui.SettleAsync();
        problems.AddRange(UnnamedIconButtons(ui));
        await ui.PressAsync(Key.Escape);

        // Compare, with its side picker open.
        await ui.ClickAsync("Show compare");
        await ui.ClickAsync("Side B");
        problems.AddRange(UnnamedIconButtons(ui));
        await ui.PressAsync(Key.Escape);
        await ui.ClickAsync("Repository");
        problems.AddRange(UnnamedIconButtons(ui));

        Assert.Empty(problems.Distinct());
    }

    [AvaloniaFact]
    public async Task Toggles_expose_their_state()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.SidebarLists.Remotes.Count > 0);

        var sidebar = ui.Find<ToggleButton>("Toggle sidebar");
        Assert.True(sidebar.IsChecked);
        await ui.ClickAsync(sidebar);
        Assert.False(sidebar.IsChecked);
        await ui.ClickAsync(sidebar);

        var origin = ui.Find<ToggleButton>("Remote origin");
        Assert.True(origin.IsChecked); // expanded
        await ui.ClickAsync(origin);
        Assert.False(origin.IsChecked);
        Assert.False(ui.Ui.SidebarLists.Remotes[0].IsExpanded);

        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading);
        var unified = ui.Find<ToggleButton>("Unified");
        Assert.True(unified.IsChecked);
        await ui.ClickAsync(unified); // clicking the chosen one keeps it chosen
        Assert.True(unified.IsChecked);
        await ui.ClickAsync("Split");
        Assert.True(ui.Find<ToggleButton>("Split").IsChecked);
        Assert.False(unified.IsChecked);
    }
}
