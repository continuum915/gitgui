using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class PreferencesTests
{
    private readonly Harness _h = new();

    [Fact]
    public async Task Recents_are_newest_first_deduplicated_and_limited_to_eight()
    {
        var paths = Enumerable.Range(1, 10).Select(i => $@"C:\repos\r{i}").ToArray();

        foreach (var path in paths)
        {
            await _h.Preferences.RecordSelectionAsync(path);
        }

        var result = await _h.Preferences.RecordSelectionAsync(paths[7]);

        Assert.Equal(8, result.RecentRepositories.Count);
        Assert.Equal(paths[7], result.RecentRepositories[0]);
        Assert.Equal(1, result.RecentRepositories.Count(path => path == paths[7]));
        Assert.Equal(paths[9], result.RecentRepositories[1]);
    }

    [Fact]
    public async Task Duplicate_detection_follows_platform_case_rules()
    {
        await _h.Preferences.RecordSelectionAsync(@"C:\Repos\A");

        var result = await _h.Preferences.RecordSelectionAsync(@"C:\repos\a");

        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 2, result.RecentRepositories.Count);
    }

    [Fact]
    public async Task Loading_drops_recents_whose_folders_no_longer_exist()
    {
        _h.Git.State = new AppState(null, [@"C:\gone", Harness.RepoA]);
        _h.Git.MissingDirectories.Add(@"C:\gone");

        var result = await _h.Preferences.LoadAsync();

        Assert.Equal([Harness.RepoA], result.RecentRepositories);
    }

    [Fact]
    public async Task A_load_failure_yields_a_warning_and_empty_values_not_an_exception()
    {
        _h.Git.LoadFailure = new IOException("disk on fire");

        var result = await _h.Preferences.LoadAsync();

        Assert.Contains("disk on fire", result.Warning);
        Assert.Empty(result.RecentRepositories);
        Assert.Null(result.CurrentRepositoryPath);
    }

    [Fact]
    public async Task A_save_failure_is_a_warning_and_the_selection_is_still_remembered_in_memory()
    {
        _h.Git.SaveFailure = new IOException("read-only");

        var result = await _h.Preferences.RecordSelectionAsync(Harness.RepoA);

        Assert.Contains("read-only", result.Warning);
        Assert.Equal([Harness.RepoA], result.RecentRepositories);
    }

    [Fact]
    public async Task A_failed_preferences_save_never_hides_a_successful_open()
    {
        _h.Git.AddRepository(Harness.RepoA, Harness.Status(Harness.Modified("one.txt")));
        _h.Git.SaveFailure = new IOException("read-only");

        var outcome = await _h.Open.OpenAsync(Harness.RepoA);

        Assert.True(outcome.IsSuccess);
        Assert.Single(outcome.Snapshot!.Status.Files);
        Assert.Contains("read-only", Assert.Single(outcome.WarningList));
        Assert.Equal(Harness.RepoA, _h.Sessions.Current!.Session.Root);
    }

    [Fact]
    public async Task A_successful_open_saves_the_selection_only_after_the_session_is_published()
    {
        _h.Git.AddRepository(Harness.RepoA, Harness.Status());
        var openedBeforeSave = false;
        _h.Sessions.SnapshotChanged += (_, _) => openedBeforeSave = _h.Git.SavedStates.Count == 0;

        await _h.Open.OpenAsync(Harness.RepoA);

        Assert.True(openedBeforeSave);
        Assert.Equal(Harness.RepoA, Assert.Single(_h.Git.SavedStates).CurrentRepositoryPath);
        Assert.Equal([Harness.RepoA], _h.Open.Recents);
    }

    [Fact]
    public async Task A_failed_open_does_not_touch_saved_preferences()
    {
        var outcome = await _h.Open.OpenAsync(@"C:\nope");

        Assert.False(outcome.IsSuccess);
        Assert.Empty(_h.Git.SavedStates);
    }

    [Fact]
    public async Task Start_reopens_the_last_repository_and_survives_unreadable_preferences()
    {
        _h.Git.AddRepository(Harness.RepoA, Harness.Status());
        _h.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]);
        var outcome = await _h.Open.StartAsync();
        Assert.True(outcome!.IsSuccess);

        var broken = new Harness();
        broken.Git.LoadFailure = new IOException("corrupt");
        var warned = await broken.Open.StartAsync();

        Assert.NotNull(warned);
        Assert.Contains("corrupt", Assert.Single(warned.WarningList));

        broken.Git.AddRepository(Harness.RepoA, Harness.Status());
        Assert.True((await broken.Open.OpenAsync(Harness.RepoA)).IsSuccess);
    }

    [Fact]
    public async Task Start_with_nothing_saved_has_nothing_to_open()
    {
        Assert.Null(await _h.Open.StartAsync());
    }
}
