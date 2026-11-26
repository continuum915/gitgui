using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Ctrl+K and the toolbar box, the popup, its keys and the Commands section.</summary>
public sealed class CommandPaletteTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Ctrl_k_opens_the_palette_with_the_cursor_in_its_filter(string theme)
    {
        using var ui = await StartAsync();

        await ui.PressAsync(Key.K, RawInputModifiers.Control);

        Assert.True(ui.Ui.Palette.IsOpen);
        Assert.True(ui.Find<TextBox>("Search commands").IsFocused);
        Assert.True(ui.Find<Button>("Palette: Fetch").IsEffectivelyVisible);
        ui.Render("palette", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Typing_filters_with_bold_matches_and_enter_runs_the_highlighted_command(string theme)
    {
        using var ui = await StartAsync();
        await ui.ClickAsync("Command palette");

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "sid");
        ui.Render("palette-filtered", Theme(theme));
        Assert.Equal("Toggle sidebar", ui.Ui.Palette.Rows[0].Label);
        await ui.PressAsync(Key.Enter);

        Assert.False(ui.Ui.Palette.IsOpen);
        await ui.UntilAsync(() => !ui.Ui.Sidebar.IsVisible);
    }

    [AvaloniaFact]
    public async Task Arrows_move_over_the_rows_and_escape_closes()
    {
        using var ui = await StartAsync();
        await ui.PressAsync(Key.K, RawInputModifiers.Control);

        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Down);
        Assert.Equal("Push", ui.Ui.Palette.Rows.Single(row => row.IsHighlighted).Label);
        await ui.PressAsync(Key.Up);
        Assert.Equal("Pull", ui.Ui.Palette.Rows.Single(row => row.IsHighlighted).Label);

        await ui.PressAsync(Key.Escape);
        Assert.False(ui.Ui.Palette.IsOpen);
    }

    [AvaloniaFact]
    public async Task Commit_puts_the_cursor_in_the_summary()
    {
        using var ui = await StartAsync();
        ui.Ui.Workspace.ShowHistoryCommand.Execute(null);
        await ui.PressAsync(Key.K, RawInputModifiers.Control);

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "commit");
        await ui.PressAsync(Key.Enter);
        await ui.SettleAsync();

        Assert.True(ui.Ui.Workspace.IsChanges);
        Assert.True(ui.Find<TextBox>("Commit summary").IsFocused);
    }

    [AvaloniaFact]
    public async Task A_row_that_opens_a_dialog_closes_the_palette_first_and_ctrl_k_is_ignored_under_the_dialog()
    {
        using var ui = await StartAsync();
        await ui.PressAsync(Key.K, RawInputModifiers.Control);
        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "open repo");
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.IsOpen);

        Assert.False(ui.Ui.Palette.IsOpen);
        await ui.PressAsync(Key.K, RawInputModifiers.Control);
        Assert.False(ui.Ui.Palette.IsOpen);
    }

    [AvaloniaFact]
    public async Task No_match_says_so()
    {
        using var ui = await StartAsync();
        await ui.PressAsync(Key.K, RawInputModifiers.Control);

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "zzq");

        Assert.Equal("No commands, branches or files match 'zzq'", ui.Find<TextBlock>("No palette matches").Text);
        ui.Render("palette-no-match", ThemeVariant.Dark);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Branches_files_and_recents_are_listed_under_the_commands(string theme)
    {
        using var ui = await StartAsync();
        await ui.PressAsync(Key.K, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.Palette.Rows.Any(row => row.Item.Section == "Branches"));

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "li");
        Assert.True(ui.Find<Button>("Palette: feature/transfer-limits").IsEffectivelyVisible);
        ui.Render("palette-sections", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Choosing_a_branch_switches_to_it()
    {
        using var ui = await StartAsync();
        await ui.PressAsync(Key.K, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.Palette.Rows.Any(row => row.Item.Section == "Branches"));

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "audit");
        await ui.PressAsync(Key.Enter);

        await ui.UntilAsync(() => ui.Git.SwitchCalls.Count == 1);
        Assert.Equal("spike/audit-trail", ui.Git.SwitchCalls[0]);
    }

    [AvaloniaFact]
    public async Task Going_to_a_file_shows_its_diff_in_changes()
    {
        using var ui = await StartAsync();
        ui.Ui.Workspace.ShowHistoryCommand.Execute(null);
        await ui.PressAsync(Key.K, RawInputModifiers.Control);

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "appsettings");
        await ui.PressAsync(Key.Enter);

        Assert.True(ui.Ui.Workspace.IsChanges);
        Assert.Equal("src/Ledger/appsettings.Development.json", ui.Ui.Changes.SelectedWorking?.Path);
        await ui.UntilAsync(() => ui.Ui.Diff.Rows.Count > 0);
    }

    [AvaloniaFact]
    public async Task Choosing_a_recent_repository_opens_it()
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.AddRepository(SampleRepository.Other, SampleRepository.Status());
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        await ui.PressAsync(Key.K, RawInputModifiers.Control);

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "ledger-web");
        await ui.PressAsync(Key.Enter);

        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == SampleRepository.Other);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Saved_recent_commands_load_at_startup_and_are_listed_first(string theme)
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = git.State with { RecentCommands = ["Split diff", "Fetch"] };
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);

        await ui.PressAsync(Key.K, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.Palette.Rows.Any(row => row.Item.Section == "Branches"));

        Assert.Equal(["Split diff", "Fetch"], ui.Ui.Palette.Rows.Where(row => row.Item.Section == "Recent").Select(row => row.Label));
        Assert.Equal("Split diff", ui.Ui.Palette.Rows.Single(row => row.IsHighlighted).Label);
        ui.Render("palette-recent", Theme(theme));
        BindingErrors.AssertNone();
    }
}
