using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The Settings dialog: Ctrl+, opens it, its pages apply and save at once, Esc closes it.</summary>
public sealed class SettingsDialogTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Ctrl_comma_opens_settings_and_each_page_applies_at_once(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);

        await ui.PressAsync(Key.OemComma, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Title == "Settings");
        Assert.True(ui.Find<Control>("General page").IsEffectivelyVisible);
        Assert.Equal("Auto-detect", Assert.IsType<TerminalOption>(ui.Find<ComboBox>("Terminal setting").SelectedItem).Label);
        Assert.False(ui.Ui.Shell.Settings.Body!.IsDiffs);
        ui.Render("settings-general", Theme(theme));

        await ui.ClickAsync("Changes settings");
        await ui.UntilAsync(() => ui.Ui.Shell.Settings.Body!.IsChanges);
        await ui.ClickAsync("Tree view setting");
        await ui.UntilAsync(() => ui.Git.SavedStates.Count > 0 && ui.Git.SavedStates[^1].Settings!.ChangeList == ChangeListLayout.Tree);
        Assert.True(ui.Ui.Changes.Options.IsTree);
        Assert.True(ui.Find<ToggleButton>("Tree view setting").IsChecked);
        ui.Render("settings-changes", Theme(theme));

        await ui.ClickAsync("Diffs settings");
        await ui.UntilAsync(() => ui.Ui.Shell.Settings.Body!.IsDiffs);
        Assert.True(ui.Find<Control>("Diffs page").IsEffectivelyVisible);
        await ui.ClickAsync("Split layout setting");
        await ui.UntilAsync(() => ui.Git.SavedStates[^1].Settings!.DiffLayout == DiffLayout.Split);
        Assert.True(ui.Ui.Diff.Layout.IsSplit);
        Assert.True(ui.Find<ToggleButton>("Split layout setting").IsChecked);
        await ui.ClickAsync("Ignore whitespace setting");
        await ui.UntilAsync(() => ui.Git.SavedStates[^1].Settings!.IgnoreWhitespace);
        Assert.True(ui.Find<CheckBox>("Ignore whitespace setting").IsChecked);
        ui.Render("settings-diffs", Theme(theme));

        await ui.PressAsync(Key.Escape);
        await ui.UntilAsync(() => !ui.Ui.Overlay.IsOpen);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_saved_tree_view_is_applied_when_the_window_opens()
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = git.State with { Settings = new AppSettings { ChangeList = ChangeListLayout.Tree } };
        });
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);

        Assert.True(ui.Ui.Changes.Options.IsTree);
        Assert.DoesNotContain(ui.Git.SavedStates, state => state.Settings!.ChangeList != ChangeListLayout.Tree);
    }

    [AvaloniaFact]
    public async Task The_theme_setting_applies_and_saves()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        ui.Ui.Shell.Settings.OpenCommand.Execute(null);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Title == "Settings");

        ui.Find<ComboBox>("Theme setting").SelectedItem = ThemePreference.Dark;

        await ui.UntilAsync(() => ui.Git.SavedStates.Any(state => state.Settings!.Theme == ThemePreference.Dark));
        Assert.Equal(ThemeVariant.Dark, Avalonia.Application.Current!.RequestedThemeVariant);
    }

    [AvaloniaFact]
    public async Task The_terminal_setting_saves_and_open_in_terminal_uses_it()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        ui.Ui.Shell.Settings.OpenCommand.Execute(null);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Title == "Settings");

        var combo = ui.Find<ComboBox>("Terminal setting");
        combo.SelectedItem = combo.Items.OfType<TerminalOption>().Single(option => option.Choice == TerminalChoice.CommandPrompt);
        await ui.UntilAsync(() => ui.Git.SavedStates.Any(state => state.Settings!.Terminal == TerminalChoice.CommandPrompt));
        await ui.PressAsync(Key.Escape);
        await ui.UntilAsync(() => !ui.Ui.Overlay.IsOpen);

        await ui.Ui.Bar.Folder.OpenInTerminalCommand.ExecuteAsync(null);

        Assert.Equal(TerminalChoice.CommandPrompt, Assert.Single(ui.Ui.H.Terminal.Choices));
    }

    [AvaloniaFact]
    public async Task The_toolbar_popup_opens_settings()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);

        await ui.ClickAsync("Settings");
        await ui.ClickAsync("Settings…");

        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Title == "Settings");
        Assert.IsType<SettingsBody>(ui.Ui.Overlay.Dialog!.Body);
    }
}
