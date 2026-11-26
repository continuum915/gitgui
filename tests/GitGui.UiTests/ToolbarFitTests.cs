using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using GitGui.App.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.Views;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>Every toolbar command is visible, with its label, at every window width.</summary>
public sealed class ToolbarFitTests
{
    private const string LongRoot = @"C:\src\settlement-reconciliation-service.quarterly-close-adjustments";
    private const string LongBranch = "feature/LED-4182-reconcile-intraday-settlement-batches-v2";

    private static readonly string[] Commands =
        ["Repository", "Branches", "Fetch", "Pull", "Push", "More push options", "Stash", "Merge", "Rebase", "Refresh", "Settings", "Command palette"];

    public static TheoryData<int, bool> Cases()
    {
        var cases = new TheoryData<int, bool>();
        foreach (var width in new[] { 900, 1000, 1100, 1280, 1440 })
        {
            cases.Add(width, false);
            cases.Add(width, true);
        }

        return cases;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Cases))]
    public async Task Every_command_is_visible_with_its_label(int width, bool longNames)
    {
        using var ui = await UiDriver.StartAsync(longNames ? ArrangeLongNames : SampleRepository.Arrange, width);
        var toolbar = ui.Window.GetVisualDescendants().OfType<ToolbarView>().Single();

        var problems = Commands.Select(name => Problem(ui.Find<Button>(name), name, toolbar)).OfType<string>().ToList();

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [AvaloniaTheory]
    [InlineData(1440, false, false)]
    [InlineData(1360, false, false)] // the opening width holds one row with the sample names
    [InlineData(1440, true, false)]
    [InlineData(1280, false, true)]
    [InlineData(900, false, true)]
    [InlineData(900, true, true)]
    public async Task A_narrow_window_puts_the_actions_on_a_second_row(int width, bool longNames, bool twoRows)
    {
        using var ui = await UiDriver.StartAsync(longNames ? ArrangeLongNames : SampleRepository.Arrange, width);
        var rows = Rows(ui);

        Assert.Equal(twoRows, rows.IsTwoRows);
        var toolbar = Strip(ui);
        Assert.Equal(twoRows ? 76 : 40, toolbar.Bounds.Height);
        Assert.Equal(twoRows, Middle(ui.Find<Button>("Fetch"), ui.Window) > Middle(ui.Find<Button>("Branches"), ui.Window) + 20);
        Assert.Equal(Middle(ui.Find<Button>("Fetch"), ui.Window), Middle(ui.Find<Button>("Rebase"), ui.Window));
        Assert.Equal(Middle(ui.Find<Button>("Branches"), ui.Window), Middle(ui.Find<Button>("Command palette"), ui.Window));
        Assert.Equal(Middle(ui.Find<Button>("Branches"), ui.Window), Middle(ui.Find<ToggleButton>("Toggle sidebar"), ui.Window));

        // Row 2 starts at the strip's left edge, under the sidebar toggle; row 1 starts after it.
        var toggleLeft = ui.Find<ToggleButton>("Toggle sidebar").TranslatePoint(default, ui.Window)!.Value.X;
        var fetchLeft = ui.Find<Button>("Fetch").TranslatePoint(default, ui.Window)!.Value.X;
        var repositoryLeft = ui.Find<Button>("Repository").TranslatePoint(default, ui.Window)!.Value.X;
        Assert.True(repositoryLeft > toggleLeft + 20, $"Repository at {repositoryLeft}, toggle at {toggleLeft}");
        Assert.Equal(twoRows, Math.Abs(fetchLeft - toggleLeft) < 1);

        // The panes start below the strip, whatever its height.
        var sidebar = ui.Window.GetVisualDescendants().OfType<SidebarView>().Single();
        Assert.True(sidebar.TranslatePoint(default, ui.Window)!.Value.Y >= toolbar.TranslatePoint(default, ui.Window)!.Value.Y + toolbar.Bounds.Height);

        if (width is 1440 or 900 && !longNames)
        {
            var name = twoRows ? "toolbar-two-rows" : "toolbar-one-row";
            ui.Render(name, ThemeVariant.Dark);
            ui.Render(name, ThemeVariant.Light);
        }
    }

    [AvaloniaTheory]
    [InlineData(1440, "Branches", "Fetch")]
    [InlineData(1440, "Stash", "Merge")]
    [InlineData(1440, "Rebase", "Refresh")]
    [InlineData(900, "Branches", "Refresh")]
    [InlineData(900, "Command palette", "Fetch")]
    [InlineData(900, "Stash", "Merge")]
    public async Task Tab_follows_the_rows_left_to_right(int width, string from, string to)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, width);
        ui.Find<Button>(from).Focus();
        await ui.SettleAsync();

        await ui.PressAsync(Key.Tab);

        Assert.Equal(to, FocusedName(ui));
    }

    [AvaloniaFact]
    public async Task A_focused_button_keeps_focus_when_it_moves_to_the_second_row()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, 1440);
        ui.Find<Button>("Fetch").Focus();
        await ui.SettleAsync();

        ui.Window.Width = 900;
        await ui.SettleAsync();

        Assert.True(Rows(ui).IsTwoRows);
        Assert.Equal("Fetch", FocusedName(ui));
    }

    [AvaloniaFact]
    public async Task Long_names_are_shortened_and_the_tooltips_name_them_in_full()
    {
        using var ui = await UiDriver.StartAsync(ArrangeLongNames, 1440);

        Assert.Equal("Open or switch repository: " + Path.GetFileName(LongRoot), ToolTip.GetTip(ui.Find<Button>("Repository")));
        Assert.Equal("Switch branch: " + LongBranch, ToolTip.GetTip(ui.Find<Button>("Branches")));
        var repository = ui.Find<Button>("Repository").Bounds.Width;
        var branch = ui.Find<Button>("Branches").Bounds.Width;
        Assert.True(repository <= 290 && branch <= 290, $"Repository {repository:0} px, Branches {branch:0} px; each at most 290");

        ui.Render("toolbar-long-names", ThemeVariant.Dark);
        ui.Render("toolbar-long-names", ThemeVariant.Light);
    }

    private static void ArrangeLongNames(FakeGit git)
    {
        git.AddRepository(LongRoot, new GitRepositoryStatus(new GitRepositoryBranchStatus(LongBranch, "origin/" + LongBranch, 2, 0), [], false));
        git.State = new AppState(LongRoot, [LongRoot]);
    }

    private static ToolbarRows Rows(UiDriver ui) => ui.Window.GetVisualDescendants().OfType<ToolbarRows>().Single();

    // The strip in MainWindow that holds the sidebar toggle and the toolbar.
    private static Border Strip(UiDriver ui) => ui.Window.GetVisualDescendants().OfType<ToolbarView>().Single().FindAncestorOfType<Border>()!;

    // Vertical centre in the window: the palette box is 26 px high, the other buttons 28.
    private static double Middle(Visual control, Visual window) => control.TranslatePoint(default, window)!.Value.Y + control.Bounds.Height / 2;

    private static string? FocusedName(UiDriver ui) =>
        (ui.Window.FocusManager?.GetFocusedElement() as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
            .Select(AutomationProperties.GetName).FirstOrDefault(name => !string.IsNullOrEmpty(name));

    // Visible, not squeezed below its own width, and wholly inside the toolbar.
    private static string? Problem(Button button, string name, Visual toolbar)
    {
        if (!button.IsEffectivelyVisible)
        {
            return $"{name} is hidden";
        }

        var origin = button.TranslatePoint(default, toolbar) ?? default;
        if (origin.X < 0 || origin.X + button.Bounds.Width > toolbar.Bounds.Width + 0.5 || origin.Y < 0 || origin.Y + button.Bounds.Height > toolbar.Bounds.Height + 0.5)
        {
            return $"{name} is outside the toolbar (x {origin.X:0}, width {button.Bounds.Width:0}, toolbar {toolbar.Bounds.Width:0})";
        }

        var wanted = button.DesiredSize.Width - button.Margin.Left - button.Margin.Right; // DesiredSize includes the margin
        return wanted > button.Bounds.Width + 0.5 ? $"{name} is cut to {button.Bounds.Width:0} of {wanted:0}" : null;
    }
}
