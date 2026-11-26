using GitGui.Domain.App;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class DiffLayoutPreferenceTests
{
    private readonly Harness _h = new();

    [Fact]
    public async Task The_saved_layout_is_loaded_and_saving_it_keeps_every_other_preference()
    {
        _h.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]) { Theme = ThemePreference.Dark, DiffLayout = DiffLayout.Split };
        Assert.Equal(DiffLayout.Split, (await _h.Preferences.LoadAsync()).DiffLayout);

        await _h.Preferences.SetDiffLayoutAsync(DiffLayout.Unified);
        await _h.Preferences.SetThemeAsync(ThemePreference.Light);

        var saved = _h.Git.SavedStates[^1];
        Assert.Equal((DiffLayout.Unified, ThemePreference.Light, Harness.RepoA), (saved.DiffLayout, saved.Theme, saved.CurrentRepositoryPath));
    }

    [Fact]
    public async Task An_undefined_layout_is_saved_as_unified()
    {
        await _h.Preferences.SetDiffLayoutAsync((DiffLayout)7);

        Assert.Equal(DiffLayout.Unified, Assert.Single(_h.Git.SavedStates).DiffLayout);
    }

    [Theory]
    [InlineData("""{ "recentRepositoryPaths": [] }""", DiffLayout.Unified)]
    [InlineData("""{ "recentRepositoryPaths": [], "diffLayout": "split" }""", DiffLayout.Split)]
    [InlineData("""{ "recentRepositoryPaths": [], "diffLayout": 9 }""", DiffLayout.Unified)]
    public async Task The_store_reads_old_files_and_unknown_values(string json, DiffLayout expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}", "state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json);

        Assert.Equal(expected, (await new JsonAppStateStore(path).LoadAsync()).DiffLayout);
    }

    [Fact]
    public async Task The_store_writes_the_layout_as_a_readable_name()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}", "state.json");
        var store = new JsonAppStateStore(path);

        await store.SaveAsync(new AppState(null, []) { DiffLayout = DiffLayout.Split });

        Assert.Contains("\"diffLayout\": \"split\"", await File.ReadAllTextAsync(path));
        Assert.Equal(DiffLayout.Split, (await store.LoadAsync()).DiffLayout);
    }
}
