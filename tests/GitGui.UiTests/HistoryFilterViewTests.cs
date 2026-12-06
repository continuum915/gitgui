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
        await ui.HoverAsync(ui.Find<ListBox>("Commits")); // the tab's tooltip would cover the box in snapshots
        ToolTip.SetIsOpen(ui.Find<Control>("Show history"), false);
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

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_finished_prefix_shows_as_a_chip_in_the_box(string theme)
    {
        using var ui = await StartInHistoryAsync();
        var box = ui.Find<TextBox>("Filter history");

        await ui.TypeAsync(box, "author:mara ");
        await ui.TypeAsync(box, "path:src/Ledger ");
        await ui.TypeAsync(box, "limit");
        await ui.UntilAsync(() => ui.Ui.History.Filter.Matches is not null);
        await ui.SettleAsync();

        Assert.Equal("limit", box.Text);
        Assert.True(ui.Find<Border>("author: mara").IsEffectivelyVisible);
        Assert.True(ui.Find<Border>("path: src/Ledger").IsEffectivelyVisible);
        var remove = ui.Find<Button>("Remove author: mara");
        Assert.True(remove.Focusable && remove.IsTabStop);
        ui.Render("history-filter-chips", theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task The_chip_button_removes_it()
    {
        using var ui = await StartInHistoryAsync();
        await ui.TypeAsync(ui.Find<TextBox>("Filter history"), "author:mara ");
        await ui.UntilAsync(() => ui.Ui.History.Filter.IsFiltering);

        await ui.ClickAsync("Remove author: mara");
        await ui.UntilAsync(() => !ui.Ui.History.Filter.IsFiltering);

        Assert.Empty(ui.FindAll<Border>("author: mara"));
    }

    [AvaloniaFact]
    public async Task Backspace_at_the_start_of_the_text_removes_the_last_chip()
    {
        using var ui = await StartInHistoryAsync();
        var box = ui.Find<TextBox>("Filter history");
        await ui.TypeAsync(box, "author:mara ");
        await ui.TypeAsync(box, "path:src ");
        box.CaretIndex = 0;

        await ui.PressAsync(Key.Back);

        Assert.Equal("author", Assert.Single(ui.Ui.History.Filter.Chips).Key);
        Assert.Empty(ui.FindAll<Border>("path: src"));
    }

    [AvaloniaFact]
    public async Task Backspace_inside_the_text_edits_the_text_and_keeps_the_chips()
    {
        using var ui = await StartInHistoryAsync();
        var box = ui.Find<TextBox>("Filter history");
        await ui.TypeAsync(box, "author:mara ");
        await ui.TypeAsync(box, "ab");
        box.CaretIndex = 2;

        await ui.PressAsync(Key.Back);

        Assert.Equal("a", box.Text);
        Assert.Single(ui.Ui.History.Filter.Chips);
    }

    private static GitGui.Domain.Git.GitCommitSummary Elsewhere { get; } =
        new("e1e2e3e4e5e6e7e8e9e0e1e2e3e4e5e6e7e8e9e0", "Spike: audit trail storage", "Jonas Weber", DateTimeOffset.Now.AddMinutes(-5), []);

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task All_branches_in_the_dropdown_lists_other_branches_and_keeps_the_graph(string theme)
    {
        using var ui = await StartInHistoryAsync();
        ui.Git.OtherBranchesLog.Add(Elsewhere);
        var current = ui.Ui.History.Commits.Count;
        var dropdown = ui.Find<ComboBox>("History branches");
        Assert.Equal("Current branch", dropdown.SelectedItem?.ToString());

        dropdown.SelectedIndex = 1;
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count == current + 1);
        await ui.SettleAsync();

        Assert.Contains(ui.Ui.History.Commits, row => row.Subject == Elsewhere.Subject);
        Assert.Equal(current + 1, VisibleGraphCells(ui));
        Assert.Empty(ui.FindAll<TextBlock>("History matches"));
        ui.Render("history-all-branches", theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Clicking_a_tag_on_another_branch_finds_it_in_all_branches()
    {
        using var ui = await StartInHistoryAsync();
        ui.Git.OtherBranchesLog.Add(Elsewhere);
        ui.Git.Details[Elsewhere.Id] = new GitGui.Domain.Git.GitCommitDetails(Elsewhere, "", []);
        ui.Ui.H.Tags.Tags.Add(new GitGui.Domain.Git.GitTag("spike-1", Elsewhere.Id, false, DateTimeOffset.Now));
        ui.Ui.SidebarLists.Tags.Reload();
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Tags.Count == 1);

        await ui.ClickAsync("Tag spike-1");
        await ui.UntilAsync(() => ui.Ui.History.SelectedCommit?.Summary.Id == Elsewhere.Id);

        Assert.Equal("All branches", ui.Find<ComboBox>("History branches").SelectedItem?.ToString());
    }

    [AvaloniaFact]
    public async Task Pasting_a_commit_id_selects_that_commit_and_empties_the_box()
    {
        using var ui = await StartInHistoryAsync();
        var target = ui.Ui.History.Commits[3].Summary;
        var all = ui.Ui.History.Commits.Count;
        var box = ui.Find<TextBox>("Filter history");
        ui.Ui.History.Filter.Delay = (_, token) => Task.Delay(10, token); // a real pause: the search runs after the box's update

        await ui.TypeAsync(box, target.Id[..7]);
        await ui.UntilAsync(() => ui.Ui.History.SelectedCommit?.Summary.Id == target.Id);
        await ui.SettleAsync();

        Assert.Equal(all, ui.Ui.History.Commits.Count);
        Assert.True(string.IsNullOrEmpty(box.Text));
        Assert.Same(ui.Ui.History.SelectedCommit, ui.Find<ListBox>("Commits").SelectedItem);
    }
}
