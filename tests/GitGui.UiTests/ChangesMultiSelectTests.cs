using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Shift and Ctrl selection in the Changes pane's Staged and Changes lists.</summary>
public sealed class ChangesMultiSelectTests
{
    private const string Account = "src/Ledger/Accounts/AccountService.cs";
    private const string Settings = "src/Ledger/appsettings.Development.json";
    private const string Importer = "src/Ledger/Import/LegacyCsvImporter.cs";

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == 3);
        return ui;
    }

    private static ListBox Working(UiDriver ui) => ui.Find<ListBox>("Unstaged changes");

    private static ListBoxItem Row(UiDriver ui, string list, string path) =>
        ui.Find<ListBox>(list).GetVisualDescendants().OfType<ListBoxItem>()
            .Single(item => item.DataContext is ChangeEntryViewModel entry && entry.Path == path);

    private static string[] ListSelected(UiDriver ui) =>
        [.. Working(ui).SelectedItems!.Cast<ChangeEntryViewModel>().Select(entry => entry.Path).Order()];

    private static string[] Selected(UiDriver ui) => [.. ui.Ui.Changes.Selection.Paths(ChangeSection.Working).Order()];

    [AvaloniaFact]
    public async Task Ctrl_click_adds_a_row_the_diff_stays_and_a_filter_keeps_what_it_still_shows()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer));
        await ui.ClickAsync(Row(ui, "Unstaged changes", Account), RawInputModifiers.Control);

        Assert.Equal([Account, Importer], Selected(ui));
        Assert.Equal(Importer, ui.Ui.Changes.SelectedWorking?.Path); // the diff stays on the first row clicked
        Assert.True(ui.Ui.Changes.Selection.IsMultiple);

        await ui.TypeAsync(ui.Find<TextBox>("Filter changed files"), "Account");
        await ui.SettleAsync();
        Assert.Equal([Account], ListSelected(ui)); // the importer is hidden, so it is no longer selected
        Assert.Equal([Account], Selected(ui));
        Assert.Equal(Account, ui.Ui.Changes.SelectedWorking?.Path); // and the diff moves to the row still shown
        Assert.Equal(Account, ui.Ui.Diff.Header?.Entry?.Path);
    }

    [AvaloniaFact]
    public async Task Shift_click_selects_the_range_and_the_diff_shows_its_top_row()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer));
        await ui.ClickAsync(Row(ui, "Unstaged changes", Account), RawInputModifiers.Shift);

        Assert.Equal([Account, Settings, Importer], Selected(ui));
        Assert.Equal([Account, Settings, Importer], ListSelected(ui));
        Assert.Equal(Account, ui.Ui.Changes.SelectedWorking?.Path);
    }

    [AvaloniaFact]
    public async Task Ctrl_clicking_the_primary_row_away_keeps_the_rest_and_the_tree_switch_keeps_them_all()
    {
        using var ui = await StartAsync();
        await ui.ClickAsync(Row(ui, "Unstaged changes", Account));
        await ui.PressAsync(Key.A, RawInputModifiers.Control);
        Assert.Equal([Account, Settings, Importer], Selected(ui));

        await ui.ClickAsync(Row(ui, "Unstaged changes", Account), RawInputModifiers.Control);
        Assert.Equal([Settings, Importer], ListSelected(ui));
        Assert.Equal([Settings, Importer], Selected(ui));

        await ui.ClickAsync("Group by folder");
        await ui.SettleAsync();
        Assert.Equal([Settings, Importer], ListSelected(ui));
        Assert.Equal([Settings, Importer], Selected(ui));
    }

    [AvaloniaFact]
    public async Task Shift_click_then_space_stages_the_whole_range()
    {
        using var ui = await StartAsync();
        await ui.ClickAsync(Row(ui, "Unstaged changes", Account));
        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer), RawInputModifiers.Shift);

        await ui.PressAsync(Key.Space);
        await ui.UntilAsync(() => ui.Git.IndexCalls.Count > 0);

        Assert.Equal("stage", ui.Git.IndexCalls[^1].Operation);
        Assert.Equal([Account, Settings, Importer], ui.Git.IndexCalls[^1].Paths.Order());
    }

    [AvaloniaFact]
    public async Task A_row_button_stages_the_selection_it_is_part_of_and_only_its_own_file_otherwise()
    {
        using var ui = await StartAsync();
        await ui.ClickAsync(Row(ui, "Unstaged changes", Account));
        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer), RawInputModifiers.Control);

        await ui.HoverAsync(Row(ui, "Unstaged changes", Importer));
        await ui.ClickAsync("Stage " + Importer);
        await ui.UntilAsync(() => ui.Git.IndexCalls.Count == 1);
        Assert.Equal([Account, Importer], ui.Git.IndexCalls[^1].Paths.Order());

        await ui.HoverAsync(Row(ui, "Unstaged changes", Settings));
        await ui.ClickAsync("Stage " + Settings);
        await ui.UntilAsync(() => ui.Git.IndexCalls.Count == 2);
        Assert.Equal([Settings], ui.Git.IndexCalls[^1].Paths);
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task The_row_menu_stages_the_selected_files_and_turns_off_file_history(string theme)
    {
        using var ui = await StartAsync();
        await ui.ClickAsync(Row(ui, "Unstaged changes", Account));
        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer), RawInputModifiers.Control);

        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer), RawInputModifiers.None, MouseButton.Right);

        Assert.True(Working(ui).ContextMenu!.IsOpen);
        Assert.Equal([Account, Importer], ListSelected(ui)); // a right-click on a selected row keeps the selection
        Assert.Equal("Stage 2 files", ui.Find<MenuItem>("Stage selected").Header);
        Assert.False(ui.Find<MenuItem>("File history").IsEffectivelyEnabled);
        Assert.False(ui.Find<MenuItem>("Blame").IsEffectivelyEnabled);
        ui.Render("changes-multi-select", theme == "Dark" ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light);

        await ui.ClickAsync("Stage selected");
        await ui.UntilAsync(() => ui.Git.IndexCalls.Count > 0);
        Assert.Equal([Account, Importer], ui.Git.IndexCalls[^1].Paths.Order());
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task The_row_menu_discards_the_selected_files_after_one_confirmation(string theme)
    {
        using var ui = await StartAsync();
        await ui.ClickAsync(Row(ui, "Unstaged changes", Account));
        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer), RawInputModifiers.Control);

        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer), RawInputModifiers.None, MouseButton.Right);

        Assert.Equal("Discard changes to 2 files…", ui.Find<MenuItem>("Discard selected").Header);
        ui.Render("changes-discard-menu", theme == "Dark" ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light);
        await ui.ChooseAsync("Discard selected");
        Assert.Equal("Discard changes to 2 files?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Empty(ui.Git.DiscardCalls);
        ui.Render("changes-discard-dialog", theme == "Dark" ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light);

        await ui.ClickAsync("Discard changes");
        await ui.UntilAsync(() => ui.Git.DiscardCalls.Count == 1);
        Assert.Equal([Account, Importer], ui.Git.DiscardCalls[0].Paths.Order());
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Selecting_a_staged_file_clears_every_row_selected_in_changes()
    {
        using var ui = await StartAsync();
        await ui.ClickAsync(Row(ui, "Unstaged changes", Account));
        await ui.ClickAsync(Row(ui, "Unstaged changes", Importer), RawInputModifiers.Shift);

        await ui.ClickAsync(Row(ui, "Staged changes", "docs/transfer-limits.md"));

        Assert.Empty(Working(ui).SelectedItems!);
        Assert.Empty(Selected(ui));
        Assert.Equal(["docs/transfer-limits.md"], ui.Ui.Changes.Selection.Paths(ChangeSection.Staged));
    }
}
