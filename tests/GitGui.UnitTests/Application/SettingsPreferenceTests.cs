using GitGui.Domain.App;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class SettingsPreferenceTests
{
    private static readonly AppSettings DarkSplit = new() { Theme = ThemePreference.Dark, DiffLayout = DiffLayout.Split };

    private readonly Harness _h = new();

    [Fact]
    public async Task The_saved_settings_are_loaded()
    {
        _h.Git.State = new AppState(null, []) { Settings = DarkSplit };

        var result = await _h.Preferences.LoadAsync();

        Assert.Equal(DarkSplit, result.Settings);
    }

    [Fact]
    public async Task A_state_written_before_settings_existed_loads_its_top_level_theme_and_layout()
    {
        _h.Git.State = new AppState(null, []) { Theme = ThemePreference.Light, DiffLayout = DiffLayout.Split };

        var result = await _h.Preferences.LoadAsync();

        Assert.Equal(new AppSettings { Theme = ThemePreference.Light, DiffLayout = DiffLayout.Split }, result.Settings);
    }

    [Fact]
    public async Task After_the_next_save_settings_are_the_only_copy()
    {
        _h.Git.State = new AppState(null, []) { Theme = ThemePreference.Light, DiffLayout = DiffLayout.Split };
        await _h.Preferences.LoadAsync();

        await _h.Preferences.RecordSelectionAsync(Harness.RepoA);

        var saved = Assert.Single(_h.Git.SavedStates);
        Assert.Equal((ThemePreference.Light, DiffLayout.Split), (saved.Settings!.Theme, saved.Settings.DiffLayout));
        Assert.Null(saved.Theme);
        Assert.Null(saved.DiffLayout);
    }

    [Fact]
    public async Task Updating_one_setting_keeps_the_other_settings_and_the_rest_of_the_state()
    {
        var groups = new[] { new RepositoryGroup("Work", new[] { Harness.RepoA }) };
        _h.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]) { Settings = DarkSplit, RepositoryGroups = groups, RecentCommands = ["Fetch"], SidebarHidden = true };
        await _h.Preferences.LoadAsync();

        await _h.Preferences.UpdateSettingsAsync(settings => settings with { Theme = ThemePreference.Light });

        var saved = Assert.Single(_h.Git.SavedStates);
        Assert.Equal(DarkSplit with { Theme = ThemePreference.Light }, saved.Settings);
        Assert.Equal((Harness.RepoA, true), (saved.CurrentRepositoryPath, saved.SidebarHidden));
        Assert.Equal([Harness.RepoA], saved.RecentRepositoryPaths);
        Assert.Equal(["Fetch"], saved.RecentCommands);
        var group = Assert.Single(saved.RepositoryGroups);
        Assert.Equal("Work", group.Name);
        Assert.Equal([Harness.RepoA], group.Paths);
    }

    [Fact]
    public async Task The_changes_view_round_trips_and_older_files_load_as_a_list()
    {
        var path = TempStatePath();
        await File.WriteAllTextAsync(path, """{ "recentRepositoryPaths": [], "settings": { "theme": "dark" } }""");
        var store = new JsonAppStateStore(path);
        Assert.Equal(ChangeListLayout.List, (await store.LoadAsync()).Settings!.ChangeList);

        await store.SaveAsync(new AppState(null, []) { Settings = new AppSettings { ChangeList = ChangeListLayout.Tree } });

        Assert.Contains("\"changeList\": \"tree\"", await File.ReadAllTextAsync(path));
        Assert.Equal(ChangeListLayout.Tree, (await store.LoadAsync()).Settings!.ChangeList);
    }

    [Fact]
    public async Task The_terminal_round_trips_and_older_files_load_as_auto_detect()
    {
        var path = TempStatePath();
        await File.WriteAllTextAsync(path, """{ "recentRepositoryPaths": [], "settings": { "theme": "dark" } }""");
        var store = new JsonAppStateStore(path);
        Assert.Equal(TerminalChoice.AutoDetect, (await store.LoadAsync()).Settings!.Terminal);

        await store.SaveAsync(new AppState(null, []) { Settings = new AppSettings { Terminal = TerminalChoice.GitBash } });

        Assert.Contains("\"terminal\": \"gitBash\"", await File.ReadAllTextAsync(path));
        Assert.Equal(TerminalChoice.GitBash, (await store.LoadAsync()).Settings!.Terminal);
    }

    [Fact]
    public async Task A_file_without_settings_takes_ignore_whitespace_from_the_file_tab()
    {
        _h.Git.State = new AppState(null, []) { FileHistory = new FileHistoryOptions(FileHistoryView.Blame, true) };

        var result = await _h.Preferences.LoadAsync();

        Assert.True(result.Settings.IgnoreWhitespace);
    }

    [Fact]
    public async Task Ignore_whitespace_round_trips_and_defaults_to_off()
    {
        var path = TempStatePath();
        await File.WriteAllTextAsync(path, """{ "recentRepositoryPaths": [], "settings": { "theme": "dark" } }""");
        var store = new JsonAppStateStore(path);
        Assert.False((await store.LoadAsync()).Settings!.IgnoreWhitespace);

        await store.SaveAsync(new AppState(null, []) { Settings = new AppSettings { IgnoreWhitespace = true } });

        Assert.Contains("\"ignoreWhitespace\": true", await File.ReadAllTextAsync(path));
        Assert.True((await store.LoadAsync()).Settings!.IgnoreWhitespace);
    }

    [Fact]
    public async Task An_undefined_changes_view_is_saved_as_a_list()
    {
        await _h.Preferences.UpdateSettingsAsync(settings => settings with { ChangeList = (ChangeListLayout)5 });

        Assert.Equal(ChangeListLayout.List, Assert.Single(_h.Git.SavedStates).Settings!.ChangeList);
    }

    [Fact]
    public async Task Other_saves_keep_the_settings()
    {
        _h.Git.State = new AppState(null, []) { Settings = DarkSplit };
        await _h.Preferences.LoadAsync();

        await _h.Preferences.RecordSelectionAsync(Harness.RepoA);

        Assert.Equal(DarkSplit, Assert.Single(_h.Git.SavedStates).Settings);
    }

    [Fact]
    public async Task A_failed_save_is_a_warning_and_keeps_the_change_for_this_session()
    {
        _h.Git.SaveFailure = new IOException("read-only");

        var result = await _h.Preferences.UpdateSettingsAsync(settings => settings with { Theme = ThemePreference.Dark });

        Assert.Contains("Settings could not be saved", result.Warning);
        Assert.Contains("read-only", result.Warning);
        Assert.Equal(ThemePreference.Dark, result.Settings.Theme);
    }

    [Fact]
    public async Task Undefined_values_are_saved_as_their_defaults()
    {
        await _h.Preferences.UpdateSettingsAsync(settings => settings with { Theme = (ThemePreference)42, DiffLayout = (DiffLayout)7 });

        Assert.Equal(AppSettings.Default, Assert.Single(_h.Git.SavedStates).Settings);
    }

    [Theory]
    [InlineData("""{ "currentRepositoryPath": "C:\r", "recentRepositoryPaths": ["C:\r"] }""", ThemePreference.System, DiffLayout.Unified)]
    [InlineData("""{ "recentRepositoryPaths": [], "theme": "dark", "diffLayout": "split" }""", ThemePreference.Dark, DiffLayout.Split)]
    [InlineData("""{ "recentRepositoryPaths": [], "theme": 2 }""", ThemePreference.Light, DiffLayout.Unified)]
    [InlineData("""{ "recentRepositoryPaths": [], "theme": 42, "diffLayout": 9 }""", ThemePreference.System, DiffLayout.Unified)]
    [InlineData("""{ "recentRepositoryPaths": [], "theme": "dark", "settings": { "theme": "light" } }""", ThemePreference.Light, DiffLayout.Unified)]
    [InlineData("""{ "recentRepositoryPaths": [], "settings": { "theme": 42, "diffLayout": "split" } }""", ThemePreference.System, DiffLayout.Split)]
    public async Task The_store_reads_old_files_new_files_names_numbers_and_unknown_values(string json, ThemePreference theme, DiffLayout layout)
    {
        var path = TempStatePath();
        await File.WriteAllTextAsync(path, json);

        var state = await new JsonAppStateStore(path).LoadAsync();

        Assert.Equal(new AppSettings { Theme = theme, DiffLayout = layout }, state.Settings);
        Assert.Null(state.Theme);
        Assert.Null(state.DiffLayout);
    }

    [Fact]
    public async Task The_store_writes_settings_as_readable_names_and_reads_them_back()
    {
        var path = TempStatePath();
        var store = new JsonAppStateStore(path);

        await store.SaveAsync(new AppState(null, []) { Settings = DarkSplit });

        var json = await File.ReadAllTextAsync(path);
        Assert.Contains("\"theme\": \"dark\"", json);
        Assert.Contains("\"diffLayout\": \"split\"", json);
        Assert.Equal(DarkSplit, (await store.LoadAsync()).Settings);
    }

    private static string TempStatePath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}", "state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }
}
