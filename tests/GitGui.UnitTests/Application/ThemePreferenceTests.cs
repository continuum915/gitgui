using GitGui.Domain.App;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class ThemePreferenceTests
{
    private readonly Harness _h = new();

    [Fact]
    public async Task The_saved_theme_is_loaded()
    {
        _h.Git.State = new AppState(null, []) { Theme = ThemePreference.Dark };

        var result = await _h.Preferences.LoadAsync();

        Assert.Equal(ThemePreference.Dark, result.Theme);
    }

    [Fact]
    public async Task Setting_the_theme_keeps_the_current_repository_and_recents()
    {
        _h.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]);
        await _h.Preferences.LoadAsync();

        await _h.Preferences.SetThemeAsync(ThemePreference.Light);

        var saved = Assert.Single(_h.Git.SavedStates);
        Assert.Equal(ThemePreference.Light, saved.Theme);
        Assert.Equal(Harness.RepoA, saved.CurrentRepositoryPath);
        Assert.Equal([Harness.RepoA], saved.RecentRepositoryPaths);
    }

    [Fact]
    public async Task Recording_a_repository_keeps_the_theme()
    {
        _h.Git.State = new AppState(null, []) { Theme = ThemePreference.Dark };
        await _h.Preferences.LoadAsync();

        await _h.Preferences.RecordSelectionAsync(Harness.RepoA);

        Assert.Equal(ThemePreference.Dark, Assert.Single(_h.Git.SavedStates).Theme);
    }

    [Fact]
    public async Task A_failed_theme_save_is_a_warning_not_an_exception()
    {
        _h.Git.SaveFailure = new IOException("read-only");

        var result = await _h.Preferences.SetThemeAsync(ThemePreference.Dark);

        Assert.Contains("theme could not be saved", result.Warning);
        Assert.Contains("read-only", result.Warning);
        Assert.Equal(ThemePreference.Dark, result.Theme);
    }

    [Fact]
    public async Task An_undefined_theme_is_saved_as_system()
    {
        await _h.Preferences.SetThemeAsync((ThemePreference)42);

        Assert.Equal(ThemePreference.System, Assert.Single(_h.Git.SavedStates).Theme);
    }

    [Theory]
    [InlineData("""{ "currentRepositoryPath": "C:\\r", "recentRepositoryPaths": ["C:\\r"] }""", ThemePreference.System)]
    [InlineData("""{ "recentRepositoryPaths": [], "theme": "dark" }""", ThemePreference.Dark)]
    [InlineData("""{ "recentRepositoryPaths": [], "theme": 2 }""", ThemePreference.Light)]
    [InlineData("""{ "recentRepositoryPaths": [], "theme": 42 }""", ThemePreference.System)]
    public async Task The_store_reads_old_files_names_numbers_and_unknown_values(string json, ThemePreference expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}", "state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json);

        var state = await new JsonAppStateStore(path).LoadAsync();

        Assert.Equal(expected, state.Theme);
    }

    [Fact]
    public async Task The_store_writes_the_theme_as_a_readable_name_and_reads_it_back()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}", "state.json");
        var store = new JsonAppStateStore(path);

        await store.SaveAsync(new AppState(null, []) { Theme = ThemePreference.Light });

        Assert.Contains("\"theme\": \"light\"", await File.ReadAllTextAsync(path));
        Assert.Equal(ThemePreference.Light, (await store.LoadAsync()).Theme);
    }
}
