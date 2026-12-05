using GitGui.Application.Preferences;
using GitGui.Domain.App;
using GitGui.Infrastructure.Git;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>Groups are saved with the other preferences and normalized on load.</summary>
public sealed class RepositoryGroupsPreferenceTests
{
    private readonly Harness _h = new();

    [Fact]
    public async Task Groups_are_normalized_on_load_and_saved_with_every_other_preference()
    {
        _h.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]) { Settings = new AppSettings { Theme = ThemePreference.Dark }, RepositoryGroups = [new(" work ", [Harness.RepoB]), new("WORK", [@"C:\repos\c"])] };

        var loaded = await _h.Preferences.LoadAsync();
        Assert.Equal("work", Assert.Single(loaded.RepositoryGroups).Name);
        Assert.Equal([Harness.RepoB, @"C:\repos\c"], loaded.RepositoryGroups[0].Paths);

        var result = await _h.Preferences.SetRepositoryGroupsAsync([new("Home", [Harness.RepoA]) { Collapsed = true }]);
        await _h.Preferences.UpdateSettingsAsync(settings => settings with { Theme = ThemePreference.Light });

        Assert.Null(result.Warning);
        var saved = _h.Git.SavedStates[^1];
        Assert.Equal(("Home", true), (saved.RepositoryGroups.Single().Name, saved.RepositoryGroups.Single().Collapsed));
        Assert.Equal((ThemePreference.Light, Harness.RepoA), (saved.Settings!.Theme, saved.CurrentRepositoryPath));
        Assert.Equal([Harness.RepoA], saved.RecentRepositoryPaths);
    }

    [Fact]
    public async Task A_failed_save_keeps_the_previous_groups_and_warns()
    {
        await _h.Preferences.SetRepositoryGroupsAsync([new("Work", [Harness.RepoA])]);
        _h.Git.SaveFailure = new IOException("disk full");

        var result = await _h.Preferences.SetRepositoryGroupsAsync([]);

        Assert.Contains("Repository groups could not be saved: disk full", result.Warning);
        Assert.Equal("Work", Assert.Single(result.RepositoryGroups).Name);

        _h.Git.SaveFailure = null;
        await _h.Preferences.UpdateSettingsAsync(settings => settings with { Theme = ThemePreference.Dark });
        Assert.Equal("Work", Assert.Single(_h.Git.SavedStates[^1].RepositoryGroups).Name);
    }

    [Fact]
    public async Task Missing_group_members_are_kept_while_missing_recents_are_dropped()
    {
        _h.Git.State = new AppState(null, [@"C:\gone", Harness.RepoA]) { RepositoryGroups = [new("Work", [@"C:\gone"])] };
        _h.Git.MissingDirectories.Add(@"C:\gone");

        var loaded = await _h.Preferences.LoadAsync();

        Assert.Equal([Harness.RepoA], loaded.RecentRepositories);
        Assert.Equal([@"C:\gone"], loaded.RepositoryGroups.Single().Paths);
    }

    [Fact]
    public async Task Real_store_and_locator_keep_groups_and_recents_across_a_reload_even_when_a_member_folder_is_deleted()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}");
        var kept = Directory.CreateDirectory(Path.Combine(directory, "kept")).FullName;
        var deleted = Directory.CreateDirectory(Path.Combine(directory, "deleted")).FullName;
        var statePath = Path.Combine(directory, "state", "state.json");
        RepositoryPreferencesService Preferences() => new(new JsonAppStateStore(statePath), new GitRepositoryLocator(new GitProcessRunner()));
        try
        {
            var first = Preferences();
            await first.LoadAsync();
            await first.RecordSelectionAsync(kept);
            await first.SetRepositoryGroupsAsync([new("Work", [kept, deleted]) { Collapsed = true }]);
            Directory.Delete(deleted);

            var reloaded = await Preferences().LoadAsync();

            Assert.Null(reloaded.Warning);
            Assert.Equal([kept], reloaded.RecentRepositories);
            var group = Assert.Single(reloaded.RepositoryGroups);
            Assert.Equal(("Work", true), (group.Name, group.Collapsed));
            Assert.Equal([deleted, kept], group.Paths);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
