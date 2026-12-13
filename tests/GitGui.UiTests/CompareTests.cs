using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The Compare mode in the real window, with snapshots in Dark and Light.</summary>
public sealed class CompareTests
{
    private const string Rounding = @"C:\src\ledger-service.rounding";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private const string Base = "b81d07e0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";

    private static string Tree(string key) => $"tree:{key}";

    private static async Task<UiDriver> StartInCompareAsync(Action<FakeCompare>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        var fake = ui.Ui.H.Compare;
        fake.Lists[(Tree(SampleRepository.Root), Tree(Rounding))] = FakeCompare.Files(
            FakeCompare.File("src/Ledger/Accounts/AccountService.cs"),
            FakeCompare.File("src/Ledger/Money/Rounding.cs", GitFileState.Added),
            FakeCompare.File("src/Ledger/Accounts/TransferLimitPolicy.cs", GitFileState.Deleted),
            FakeCompare.File("tests/Ledger.Tests/RoundingTests.cs"));
        fake.Lists[(Base, Tree(SampleRepository.Root))] = FakeCompare.Files(FakeCompare.File("src/Ledger/Accounts/AccountService.cs"), FakeCompare.File("src/Ledger/Accounts/TransferLimitPolicy.cs", GitFileState.Added));
        fake.Lists[(Base, Tree(Rounding))] = FakeCompare.Files(FakeCompare.File("src/Ledger/Accounts/AccountService.cs"), FakeCompare.File("src/Ledger/Money/Rounding.cs", GitFileState.Added), FakeCompare.File("tests/Ledger.Tests/RoundingTests.cs"));
        fake.Base = new CompareBase(Base, 3, 2);
        fake.Conflicts = new CompareConflicts(CompareConflictCheck.Done, ["src/Ledger/Accounts/AccountService.cs"]);
        fake.Uncommitted[Rounding] = new CompareSide(Tree(Rounding), $"head:{Rounding}", 2);
        arrange?.Invoke(fake);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        await ui.ClickAsync("Show compare");
        await ui.UntilAsync(() => ui.Ui.Compare.Sides.A.HasSide && !ui.Ui.Compare.IsLoading);
        return ui;
    }

    private static async Task ChooseBAsync(UiDriver ui, string row)
    {
        await ui.ClickAsync("Side B");
        await ui.UntilAsync(() => ui.FindAll<Button>(row).Any());
        await ui.ClickAsync(row);
        await ui.UntilAsync(() => !ui.Ui.Compare.IsLoading && ui.Ui.Compare.Summary.Text.Length > 0);
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Comparing_with_another_worktree_lists_the_files_marks_the_conflict_and_shows_the_first_diff(string theme)
    {
        using var ui = await StartInCompareAsync();
        Assert.True(ui.Find<TextBlock>("Compare message").IsEffectivelyVisible);
        Assert.True(ui.Find<StackPanel>("Select a file").IsEffectivelyVisible);

        await ChooseBAsync(ui, "Compare ledger-service.rounding · fix/rounding");
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await ui.SettleAsync();

        Assert.Equal(4, ui.Find<ListBox>("Compared files").ItemCount);
        Assert.Equal("1 file would conflict", ui.Find<TextBlock>("Conflict check").Text);
        Assert.Equal("Forked at b81d07e · A has 3 commits, B has 2", ui.Find<TextBlock>("Compare summary").Text);
        Assert.Equal("+ 2 uncommitted", ui.Find<TextBlock>("Uncommitted in B").Text);
        Assert.Equal("AccountService.cs", ui.Ui.Diff.Header?.Name);
        Assert.True(ui.Find<CheckBox>("Include uncommitted changes").IsChecked);
        ui.Render("compare-worktrees", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Identical_sides_and_sides_without_common_history_say_so(string theme)
    {
        using var ui = await StartInCompareAsync(fake => fake.Base = null);

        await ChooseBAsync(ui, "Compare main");

        Assert.Equal("No common history", ui.Find<TextBlock>("Compare summary").Text);
        Assert.Equal("A and B are identical", ui.Find<TextBlock>("Compare message").Text);
        Assert.False(ui.Find<ToggleButton>("A since base").IsEffectivelyEnabled);
        Assert.Empty(ui.FindAll<TextBlock>("Conflict check"));
        ui.Render("compare-identical", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task The_view_segments_switch_lists_and_the_tab_keeps_its_own_pane_width()
    {
        using var ui = await StartInCompareAsync();
        await ChooseBAsync(ui, "Compare ledger-service.rounding · fix/rounding");
        var middle = ui.Window.FindControl<Grid>("Panes")!.ColumnDefinitions[2];
        Assert.Equal(360, middle.Width.Value);

        await ui.ClickAsync("B since base");
        await ui.SettleAsync();

        Assert.Equal(3, ui.Find<ListBox>("Compared files").ItemCount);
        await ui.ClickAsync("Show history");
        Assert.Equal(520, middle.Width.Value);
        Assert.False(ui.FindAll<ListBox>("Compared files").Any());
    }

    [AvaloniaFact]
    public async Task The_sidebar_row_and_the_list_worktree_and_branch_hovers_open_compare_with_their_side()
    {
        using var ui = await StartInCompareAsync();
        await ui.ClickAsync("Show changes");

        await ui.ClickAsync("Compare worktrees");
        Assert.True(ui.Ui.Workspace.IsCompare);
        Assert.Contains("sel", ui.Find<Button>("Compare worktrees").Classes);

        await ui.ClickAsync("Show history");
        ui.Ui.Repositories.Mode.Apply(GitGui.Domain.App.RepositoryListMode.Expanded);
        await ui.SettleAsync();
        await ui.UnfoldOpenCloneAsync();
        await ui.HoverAsync(ui.Find<Button>("Worktree rounding in the list"));
        await ui.ClickAsync("Compare with worktree rounding from the list");
        await ui.UntilAsync(() => ui.Ui.Compare.Files.Count == 4);
        Assert.True(ui.Ui.Workspace.IsCompare);

        await ui.HoverAsync(ui.Find<Button>("Branch spike/audit-trail"));
        await ui.ClickAsync("Compare with spike/audit-trail");
        await ui.UntilAsync(() => ui.Ui.Compare.Sides.B.Selected?.Title == "spike/audit-trail" && !ui.Ui.Compare.IsLoading);
        Assert.Equal("Compare with spike/audit-trail", ToolTip.GetTip(ui.Find<Button>("Compare with spike/audit-trail")));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Compare_can_be_reached_and_used_with_the_keyboard_only()
    {
        using var ui = await StartInCompareAsync();
        await ui.ClickAsync("Show changes");

        await ui.PressAsync(Key.D3, RawInputModifiers.Control);
        Assert.True(ui.Ui.Workspace.IsCompare);
        await TabToAsync(ui, "Side B");
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Compare.Sides.B.IsOpen);
        await TabToAsync(ui, "Compare ledger-service.rounding · fix/rounding");
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Compare.Files.Count == 4);

        await TabToAsync(ui, "Compared files");
        await ui.PressAsync(Key.Down);
        await ui.UntilAsync(() => ui.Ui.Compare.SelectedFile?.File.Path == "src/Ledger/Money/Rounding.cs");
        await ui.UntilAsync(() => ui.Ui.Diff.Header?.Name == "Rounding.cs");
    }

    private static async Task TabToAsync(UiDriver ui, string name)
    {
        for (var i = 0; i < 150; i++)
        {
            var focused = ui.Window.FocusManager?.GetFocusedElement() as Avalonia.Visual;
            var focusedName = focused?.GetSelfAndVisualAncestors().OfType<Control>()
                .Select(control => Avalonia.Automation.AutomationProperties.GetName(control))
                .FirstOrDefault(text => !string.IsNullOrEmpty(text));
            if (focusedName == name)
            {
                return;
            }

            await ui.PressAsync(Key.Tab);
        }

        Assert.Fail($"Tab never reached '{name}'.");
    }
}
