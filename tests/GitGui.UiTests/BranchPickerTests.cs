using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The branch picker (filter, create, switch, held-elsewhere) and its keyboard.</summary>
public sealed class BranchPickerTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> OpenPickerAsync()
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.AddRepository(@"C:\src\ledger-service.rounding", SampleRepository.Status());
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        await ui.ClickAsync("Branches");
        await ui.UntilAsync(() => ui.Ui.BranchFilter.Local.Count == 4);
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_picker_opens_with_the_cursor_in_its_filter_and_lists_local_and_remote_branches(string theme)
    {
        using var ui = await OpenPickerAsync();

        Assert.True(ui.Find<TextBox>("Filter branches").IsFocused);
        Assert.True(ui.Find<ItemsControl>("Remote branches").IsEffectivelyVisible);
        Assert.False(ui.Ui.Picker.IsOpen); // only one toolbar picker at a time
        ui.Render("branch-picker", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Typing_filters_and_enter_switches_to_the_first_match()
    {
        using var ui = await OpenPickerAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Filter branches"), "spk");
        Assert.Equal(["spike/audit-trail"], ui.Ui.BranchFilter.Local.Select(row => row.Name));
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Git.SwitchCalls.Count == 1);

        Assert.Equal("spike/audit-trail", ui.Git.SwitchCalls[0]);
        Assert.False(ui.Ui.Branches.IsOpen);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith("Switched to spike/audit-trail", StringComparison.Ordinal) == true);
        Assert.Contains("changes came with you", ui.Ui.Overlay.Toast!.Message); // the sample has local changes
    }

    [AvaloniaFact]
    public async Task A_new_name_offers_create_which_creates_and_switches()
    {
        using var ui = await OpenPickerAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Filter branches"), "spike/limits-ui");
        Assert.True(ui.Find<Button>("Create branch").IsEffectivelyVisible);
        ui.Render("branch-picker-create", ThemeVariant.Dark);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Git.CreateCalls.Count == 1);

        Assert.Equal(("spike/limits-ui", true), ui.Git.CreateCalls[0]);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith("Created and switched to spike/limits-ui", StringComparison.Ordinal) == true);
    }

    [AvaloniaFact]
    public async Task No_match_and_no_valid_name_shows_what_names_may_contain()
    {
        using var ui = await OpenPickerAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Filter branches"), "no way");

        Assert.Equal("Branch names can use letters, digits, - _ . and /", ui.Find<TextBlock>("Branch name hint").Text);
        Assert.Empty(ui.FindAll<Button>("Create branch"));
    }

    [AvaloniaFact]
    public async Task Arrows_move_the_highlight_and_escape_closes()
    {
        using var ui = await OpenPickerAsync();

        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Down);
        Assert.True(ui.Ui.BranchFilter.Local[2].IsHighlighted);
        await ui.PressAsync(Key.Up);
        Assert.True(ui.Ui.BranchFilter.Local[1].IsHighlighted);

        await ui.PressAsync(Key.Escape);
        Assert.False(ui.Ui.Branches.IsOpen);
    }

    [AvaloniaFact]
    public async Task Choosing_a_branch_held_by_another_worktree_opens_that_worktree()
    {
        using var ui = await OpenPickerAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Filter branches"), "fix/r");
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == @"C:\src\ledger-service.rounding");

        Assert.Empty(ui.Git.SwitchCalls);
        Assert.False(ui.Ui.Branches.IsOpen);
    }
}
