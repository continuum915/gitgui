using Avalonia.Input;
using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class SettingsViewModelTests
{
    private readonly Ui _ui = new();

    private SettingsViewModel Settings => _ui.Shell.Settings;

    private async Task<SettingsBody> OpenAsync()
    {
        await _ui.Theme.LoadAsync();
        Settings.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => Settings.Body is not null);
        return Settings.Body!;
    }

    [Fact]
    public async Task Opening_shows_the_settings_dialog_on_the_general_page()
    {
        var body = await OpenAsync();

        Assert.Equal("Settings", _ui.Overlay.Dialog?.Title);
        Assert.Same(body, _ui.Overlay.Dialog?.Body);
        Assert.Equal(SettingsPage.General, body.Page);
        Assert.Equal(["General", "Changes", "Diffs", "Identities"], body.Tabs.Select(tab => tab.Label));
        Assert.True(body.Tabs[0].IsSelected);
    }

    [Fact]
    public async Task Choosing_a_tab_shows_its_page()
    {
        var body = await OpenAsync();

        body.Tabs[2].SelectCommand.Execute(null);

        Assert.Equal((false, false, true, false), (body.IsGeneral, body.IsChanges, body.IsDiffs, body.IsIdentities));
        Assert.Equal((false, false, true), (body.Tabs[0].IsSelected, body.Tabs[1].IsSelected, body.Tabs[2].IsSelected));
    }

    [Fact]
    public async Task Changing_the_theme_in_settings_applies_it_and_saves_it()
    {
        var body = await OpenAsync();

        body.Theme.Preference = ThemePreference.Dark;

        Assert.Equal(ThemePreference.Dark, _ui.Theme.Preference);
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > 0);
        Assert.Equal(ThemePreference.Dark, _ui.H.Git.SavedStates[^1].Settings!.Theme);
    }

    [Fact]
    public async Task Changing_the_layout_in_settings_applies_it_everywhere_and_saves_it()
    {
        var body = await OpenAsync();

        await body.Layout.ShowSplitCommand.ExecuteAsync(null);

        Assert.True(_ui.Diff.Layout.IsSplit);
        Assert.Equal(DiffLayout.Split, _ui.H.Git.SavedStates[^1].Settings!.DiffLayout);
    }

    [Fact]
    public async Task Choosing_tree_in_settings_groups_the_changes_pane_and_saves_it()
    {
        var body = await OpenAsync();

        await body.Changes.ShowTreeCommand.ExecuteAsync(null);

        Assert.True(_ui.Changes.Options.IsTree);
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > 0 && _ui.H.Git.SavedStates[^1].Settings!.ChangeList == ChangeListLayout.Tree);
    }

    [Fact]
    public async Task Group_by_folder_in_the_changes_pane_saves_and_shows_in_settings()
    {
        var body = await OpenAsync();

        await _ui.Changes.Options.ToggleTreeCommand.ExecuteAsync(null);

        Assert.Equal((true, false), (body.Changes.IsTree, body.Changes.IsList));
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > 0 && _ui.H.Git.SavedStates[^1].Settings!.ChangeList == ChangeListLayout.Tree);

        await _ui.Changes.Options.ToggleTreeCommand.ExecuteAsync(null);

        await Ui.UntilAsync(() => _ui.H.Git.SavedStates[^1].Settings!.ChangeList == ChangeListLayout.List);
        Assert.True(body.Changes.IsList);
    }

    [Fact]
    public void Applying_the_saved_view_does_not_save_it_again()
    {
        _ui.Changes.Options.Apply(ChangeListLayout.Tree);

        Assert.True(_ui.Changes.Options.IsTree);
        Assert.Empty(_ui.H.Git.SavedStates);
    }

    [Fact]
    public async Task A_change_made_outside_the_dialog_shows_in_it()
    {
        var body = await OpenAsync();

        await _ui.Diff.Layout.ShowSplitCommand.ExecuteAsync(null);
        _ui.Theme.Preference = ThemePreference.Light;

        Assert.True(body.Layout.IsSplit);
        Assert.Equal(ThemePreference.Light, body.Theme.Preference);
    }

    [Fact]
    public async Task Close_and_dismiss_end_the_dialog()
    {
        await OpenAsync();
        _ui.Overlay.DismissCommand.Execute(null);
        await Ui.UntilAsync(() => Settings.Body is null);

        await OpenAsync();
        _ui.Overlay.Dialog!.Buttons.Single().Command.Execute(null);
        await Ui.UntilAsync(() => Settings.Body is null);

        Assert.False(_ui.Overlay.IsOpen);
    }

    [Fact]
    public async Task Settings_is_on_the_file_menu_with_ctrl_comma()
    {
        var entry = _ui.Shell.Menu.Find("File", "Settings…");

        Assert.NotNull(entry);
        Assert.Equal(new KeyGesture(Key.OemComma, KeyModifiers.Control), entry!.Gesture);
        entry.Command!.Execute(entry.CommandParameter);
        await Ui.UntilAsync(() => Settings.Body is not null);
    }

    [Fact]
    public void Settings_is_in_the_palette_with_its_shortcut()
    {
        var item = PaletteSources.Settings(Settings);

        Assert.Equal(("Settings…", "Ctrl+,"), (item.Label, item.Shortcut));
        Assert.Same(Settings.OpenCommand, item.Command);
    }

    [Fact]
    public async Task The_shortcut_is_ignored_while_another_dialog_is_open()
    {
        _ui.Shell.Help.ShowShortcutsCommand.Execute(null);

        Assert.False(_ui.Shell.Shortcuts.OpenSettings.CanExecute(null));
        _ui.Overlay.DismissCommand.Execute(null);
        await Task.Yield();
        Assert.True(_ui.Shell.Shortcuts.OpenSettings.CanExecute(null));
    }
}
