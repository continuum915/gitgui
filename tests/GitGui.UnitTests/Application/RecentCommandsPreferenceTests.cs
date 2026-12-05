using GitGui.Domain.App;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>The palette's recently used commands are saved with the other preferences.</summary>
public sealed class RecentCommandsPreferenceTests
{
    private readonly Harness _h = new();

    private static string TempStatePath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}", "state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    [Fact]
    public async Task The_saved_list_is_loaded_and_saving_it_keeps_every_other_preference()
    {
        _h.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]) { Settings = new AppSettings { Theme = ThemePreference.Dark }, RecentCommands = ["Fetch"] };
        Assert.Equal(["Fetch"], (await _h.Preferences.LoadAsync()).RecentCommands);

        await _h.Preferences.SetRecentCommandsAsync(["Push", "Fetch"]);
        await _h.Preferences.UpdateSettingsAsync(settings => settings with { Theme = ThemePreference.Light });

        var saved = _h.Git.SavedStates[^1];
        Assert.Equal(["Push", "Fetch"], saved.RecentCommands);
        Assert.Equal((ThemePreference.Light, Harness.RepoA), (saved.Settings!.Theme, saved.CurrentRepositoryPath));
    }

    [Theory]
    [InlineData("""{ "recentRepositoryPaths": [] }""")]
    [InlineData("""{ "recentRepositoryPaths": [], "recentCommands": null }""")]
    public async Task Older_files_load_with_no_recent_commands(string json)
    {
        var path = TempStatePath();
        await File.WriteAllTextAsync(path, json);

        Assert.Empty((await new JsonAppStateStore(path).LoadAsync()).RecentCommands);
    }

    [Fact]
    public async Task The_store_round_trips_the_list()
    {
        var store = new JsonAppStateStore(TempStatePath());

        await store.SaveAsync(new AppState(null, []) { RecentCommands = ["Toggle sidebar", "Fetch"] });

        Assert.Equal(["Toggle sidebar", "Fetch"], (await store.LoadAsync()).RecentCommands);
    }
}
