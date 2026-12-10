using System.Text.Json.Nodes;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;
using GitGui.Infrastructure.Platform;

namespace GitGui.UnitTests;

public sealed class JsonAppStateStoreTests
{
    [Fact]
    public async Task LoadAsync_ReturnsEmptyWhenFileDoesNotExist()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}");
        var store = new JsonAppStateStore(Path.Combine(tempDirectory, "state.json"));

        var state = await store.LoadAsync();

        Assert.Null(state.CurrentRepositoryPath);
        Assert.Empty(state.RecentRepositoryPaths);
    }

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_RoundTripsState()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}");
        var statePath = Path.Combine(tempDirectory, "state.json");
        var store = new JsonAppStateStore(statePath);
        var expectedState = new AppState(
            "/repos/sample",
            ["/repos/sample", "/repos/another"]);

        await store.SaveAsync(expectedState);
        var actualState = await store.LoadAsync();

        Assert.Equal(expectedState.CurrentRepositoryPath, actualState.CurrentRepositoryPath);
        Assert.Equal(expectedState.RecentRepositoryPaths, actualState.RecentRepositoryPaths);
    }

    // A state.json as the app wrote it before repository groups existed (every setting set, no "repositoryGroups" key).
    private const string FileFromBeforeGroups = """
        {
          "currentRepositoryPath": "C:/repos/a",
          "recentRepositoryPaths": [
            "C:/repos/a",
            "C:/repos/b"
          ],
          "theme": "dark",
          "diffLayout": "split",
          "sidebarHidden": true,
          "paneWidths": {
            "sidebar": 250,
            "changes": 340,
            "history": 500,
            "compare": 380
          },
          "recentCommands": [
            "Fetch"
          ],
          "mergeMode": "noFastForward",
          "conflictLayout": {
            "inline": true,
            "showBase": false
          },
          "cherryPickSourceLine": true
        }
        """;

    private static string TempStatePath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}", "state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    [Fact]
    public async Task A_file_saved_before_groups_loads_unchanged_with_no_groups_and_saves_back_with_only_the_empty_groups_key()
    {
        var path = TempStatePath();
        await File.WriteAllTextAsync(path, FileFromBeforeGroups);
        var store = new JsonAppStateStore(path);

        var state = await store.LoadAsync();

        Assert.Empty(state.RepositoryGroups);
        Assert.Equal(("C:/repos/a", ThemePreference.Dark, DiffLayout.Split, true), (state.CurrentRepositoryPath, state.Settings!.Theme, state.Settings.DiffLayout, state.SidebarHidden));
        Assert.Equal(["C:/repos/a", "C:/repos/b"], state.RecentRepositoryPaths);
        Assert.Equal(new PaneWidths(250, 340, 500) { Compare = 380 }, state.PaneWidths);
        Assert.Equal((MergeMode.NoFastForward, new ConflictLayout(true, false), true), (state.MergeMode, state.ConflictLayout, state.CherryPickSourceLine));
        Assert.Equal(["Fetch"], state.RecentCommands);

        await store.SaveAsync(state);
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        Assert.Empty(saved["repositoryGroups"]!.AsArray());
        saved.Remove("repositoryGroups");
        // Keys added by later features (file history) are written with their defaults; the rest must be unchanged.
        Assert.Equal("repository", saved["ignoreDestination"]!.GetValue<string>());
        saved.Remove("fileHistory");
        saved.Remove("identities");
        saved.Remove("ignoreDestination");
        saved["paneWidths"]!.AsObject().Remove("file");
        // The theme and layout moved into settings; the old top-level keys are left empty.
        Assert.Equal(("dark", "split"), (saved["settings"]!["theme"]!.GetValue<string>(), saved["settings"]!["diffLayout"]!.GetValue<string>()));
        Assert.Null(saved["theme"]);
        Assert.Null(saved["diffLayout"]);
        saved.Remove("settings");
        saved.Remove("theme");
        saved.Remove("diffLayout");
        var expected = JsonNode.Parse(FileFromBeforeGroups)!.AsObject();
        expected.Remove("theme");
        expected.Remove("diffLayout");
        Assert.True(JsonNode.DeepEquals(expected, saved), saved.ToJsonString());
    }

    [Fact]
    public async Task Groups_round_trip_with_names_paths_and_collapsed_state()
    {
        var store = new JsonAppStateStore(TempStatePath());
        RepositoryGroup[] groups = [new("Home", ["C:/src/photos"]), new("Work", ["C:/src/api", "C:/src/ledger"]) { Collapsed = true }];

        await store.SaveAsync(new AppState(null, []) { RepositoryGroups = groups });
        var loaded = (await store.LoadAsync()).RepositoryGroups;

        Assert.Equal(groups.Select(group => (group.Name, group.Collapsed)), loaded.Select(group => (group.Name, group.Collapsed)));
        Assert.Equal(groups.Select(group => group.Paths), loaded.Select(group => group.Paths));
    }

    [Theory]
    [InlineData("""{ "recentRepositoryPaths": [], "repositoryGroups": null }""", 0)]
    [InlineData("""{ "recentRepositoryPaths": [], "repositoryGroups": [ null, { "name": "Work" }, { "name": "Home", "paths": null }, { "paths": [ "C:/x", null ] } ] }""", 3)]
    public async Task Null_groups_and_null_paths_are_repaired_to_empty(string json, int groupCount)
    {
        var path = TempStatePath();
        await File.WriteAllTextAsync(path, json);

        var groups = (await new JsonAppStateStore(path).LoadAsync()).RepositoryGroups;

        Assert.Equal(groupCount, groups.Count);
        Assert.All(groups, group => Assert.NotNull(group.Paths));
        Assert.All(groups, group => Assert.NotNull(group.Name));
        Assert.DoesNotContain(groups.SelectMany(group => group.Paths), member => member is null);
    }

    [Fact]
    public async Task Saved_identities_round_trip_and_an_older_file_loads_with_none()
    {
        var path = TempStatePath();
        var store = new JsonAppStateStore(path);
        SavedIdentity[] identities =
        [
            new("hubot", "hubot", "c@users.noreply.example.com", [new IdentityRoute("GitHub", "github.com-hubot", null)]),
            new("octocat", "octocat", "p@users.noreply.example.com", [new IdentityRoute("GitHub", "github.com", null), new IdentityRoute("Azure DevOps", null, "octocat")]),
        ];

        await store.SaveAsync(new AppState(null, []) { Identities = identities });
        var loaded = (await store.LoadAsync()).Identities;

        Assert.Equal(identities.Select(identity => (identity.Label, identity.AuthorName, identity.AuthorEmail)), loaded.Select(identity => (identity.Label, identity.AuthorName, identity.AuthorEmail)));
        Assert.Equal(identities.Select(identity => identity.Routes), loaded.Select(identity => identity.Routes));
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!["identities"]![1]!["routes"]![1]!.ToJsonString();
        Assert.Equal("""{"service":"Azure DevOps","sshHostAlias":null,"httpsUserName":"octocat"}""", json);

        await File.WriteAllTextAsync(path, FileFromBeforeGroups);
        Assert.Empty((await store.LoadAsync()).Identities);
    }

    [Fact]
    public async Task An_older_app_version_reads_a_file_with_identities_and_ignores_them()
    {
        var path = TempStatePath();
        await new JsonAppStateStore(path).SaveAsync(new AppState("C:/repos/a", ["C:/repos/a"])
        {
            Identities = [new("octocat", "octocat", "p@example.com", [new IdentityRoute("GitHub", "github.com", null)])],
        });

        // The previous release's shape: no Identities property. Unknown keys are skipped, nothing else changes.
        var older = System.Text.Json.JsonSerializer.Deserialize<StateBeforeIdentities>(
            await File.ReadAllTextAsync(path), new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.Equal(("C:/repos/a", 1), (older!.CurrentRepositoryPath, older.RecentRepositoryPaths.Count));
    }

    [Theory]
    [InlineData("""{ "recentRepositoryPaths": [], "identities": null }""", 0, 0)]
    [InlineData("""{ "recentRepositoryPaths": [], "identities": [ null, { "label": "a" }, { "label": "b", "routes": [ null, { "service": "GitHub" }, { "service": "GitHub", "sshHostAlias": "github.com" } ] } ] }""", 2, 1)]
    public async Task Null_identities_fields_and_routes_with_no_way_in_are_repaired(string json, int count, int routes)
    {
        var path = TempStatePath();
        await File.WriteAllTextAsync(path, json);

        var identities = (await new JsonAppStateStore(path).LoadAsync()).Identities;

        Assert.Equal(count, identities.Count);
        Assert.All(identities, identity => Assert.Equal("", identity.AuthorEmail));
        Assert.Equal(routes, identities.Sum(identity => identity.Routes.Count));
    }

    private sealed record StateBeforeIdentities(string? CurrentRepositoryPath, IReadOnlyList<string> RecentRepositoryPaths);
}
