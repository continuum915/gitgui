using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.Controls;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>History's filter box: Ctrl+F, the match line, the hidden graph while filtering, Esc and Clear.</summary>
public sealed class HistoryFilterViewTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static async Task<UiDriver> StartInHistoryAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        await ui.ClickAsync("Show history");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);
        ui.Ui.History.Filter.Delay = (_, _) => Task.CompletedTask;
        return ui;
    }

    private static int VisibleGraphCells(UiDriver ui) =>
        ui.Window.GetVisualDescendants().OfType<CommitGraphCell>().Count(cell => cell.IsEffectivelyVisible);

    [AvaloniaFact]
    public async Task Ctrl_F_in_history_puts_the_cursor_in_the_filter_box()
    {
        using var ui = await StartInHistoryAsync();
        var list = ui.Find<ListBox>("Commits");
        list.SelectedIndex = 0;
        await ui.SettleAsync();
        Assert.True(list.ContainerFromIndex(0)!.Focus());

        await ui.PressAsync(Key.F, RawInputModifiers.Control);

        Assert.True(ui.Find<TextBox>("Filter history").IsFocused);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Filtering_shows_the_match_line_and_hides_the_graph(string theme)
    {
        using var ui = await StartInHistoryAsync();
        var all = ui.Ui.History.Commits.Count;
        await ui.SettleAsync();
        Assert.Equal(all, VisibleGraphCells(ui));
        Assert.Empty(ui.FindAll<TextBlock>("History matches"));

        await ui.TypeAsync(ui.Find<TextBox>("Filter history"), "transfer");
        await ui.UntilAsync(() => ui.Ui.History.Filter.Matches is not null);
        await ui.SettleAsync();

        Assert.True(ui.Ui.History.Commits.Count < all);
        Assert.All(ui.Ui.History.Commits, row => Assert.Contains("transfer", row.Subject, StringComparison.OrdinalIgnoreCase));
        Assert.True(ui.Find<TextBlock>("History matches").IsEffectivelyVisible);
        Assert.Equal(0, VisibleGraphCells(ui));
        Assert.True(ui.Find<Button>("Clear history filter").IsEffectivelyVisible);
        ui.Render("history-filtered", theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Esc_in_the_box_clears_the_filter_and_brings_back_everything()
    {
        using var ui = await StartInHistoryAsync();
        var all = ui.Ui.History.Commits.Count;
        var box = ui.Find<TextBox>("Filter history");
        await ui.TypeAsync(box, "transfer");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count < all);

        box.Focus();
        await ui.PressAsync(Key.Escape);
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count == all);
        await ui.SettleAsync();

        Assert.Equal(string.Empty, box.Text);
        Assert.Equal(all, VisibleGraphCells(ui));
        Assert.Empty(ui.FindAll<TextBlock>("History matches"));
    }

    [AvaloniaFact]
    public async Task The_clear_button_clears_the_filter()
    {
        using var ui = await StartInHistoryAsync();
        var all = ui.Ui.History.Commits.Count;
        await ui.TypeAsync(ui.Find<TextBox>("Filter history"), "transfer");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count < all);

        await ui.ClickAsync("Clear history filter");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count == all);

        Assert.Equal(string.Empty, ui.Ui.History.Filter.Text);
    }

    [AvaloniaFact]
    public async Task A_date_that_is_not_understood_is_shown_under_the_box()
    {
        using var ui = await StartInHistoryAsync();
        var all = ui.Ui.History.Commits.Count;

        await ui.TypeAsync(ui.Find<TextBox>("Filter history"), "since:someday");
        await ui.UntilAsync(() => ui.Ui.History.Filter.Problem is not null);
        await ui.SettleAsync();

        Assert.StartsWith("since: doesn't understand", ui.Find<TextBlock>("History filter problem").Text, StringComparison.Ordinal);
        Assert.Equal(all, ui.Ui.History.Commits.Count);
        ui.Render("history-filter-problem", ThemeVariant.Light);
    }
}
