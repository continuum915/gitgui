using GitGui.Application.Preferences;
using GitGui.Application.Sessions;
using GitGui.Domain.App;
using GitGui.Infrastructure.Git;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>The workflow the App uses to read and change groups.</summary>
public sealed class RepositoryGroupsWorkflowTests
{
    private const string Api = @"C:\src\api";
    private const string Ledger = @"C:\src\ledger";
    private readonly Harness _h = new();

    private async Task StartWithAsync(params RepositoryGroup[] groups)
    {
        _h.Git.State = new AppState(null, [Api]) { RepositoryGroups = groups };
        await _h.Open.StartAsync();
    }

    [Fact]
    public async Task Starting_groups_come_from_the_open_workflows_single_load()
    {
        await StartWithAsync(new RepositoryGroup("Work", [Api]) { Collapsed = true });

        Assert.Equal("Work", Assert.Single(_h.Open.Groups).Name);
        Assert.Same(_h.Open.Groups, _h.Groups.Groups);
        Assert.True(_h.Groups.Groups[0].Collapsed);
    }

    [Fact]
    public async Task A_state_without_groups_starts_empty_and_saves_nothing_until_a_change()
    {
        await StartWithAsync();

        Assert.Empty(_h.Groups.Groups);
        Assert.Empty(_h.Git.SavedStates);

        var result = await _h.Groups.CreateAsync("Work", Api);

        Assert.True(result.Changed);
        Assert.Equal([Api], Assert.Single(_h.Git.SavedStates).RepositoryGroups.Single().Paths);
    }

    [Fact]
    public async Task Each_call_applies_its_rule_and_saves()
    {
        await StartWithAsync();

        await _h.Groups.CreateAsync("Work", Api);
        await _h.Groups.AddAsync("work", Ledger);
        Assert.Equal([Api, Ledger], _h.Groups.Groups.Single().Paths);

        await _h.Groups.SetCollapsedAsync("Work", true);
        Assert.True(_h.Groups.Groups.Single().Collapsed);

        await _h.Groups.RenameAsync("Work", "Clients");
        Assert.Equal("Clients", _h.Groups.Groups.Single().Name);

        await _h.Groups.RemoveAsync(Api);
        Assert.Equal([Ledger], _h.Groups.Groups.Single().Paths);

        var deleted = await _h.Groups.DeleteAsync("Clients");
        Assert.Empty(deleted.Groups);
        Assert.Empty(_h.Git.SavedStates[^1].RepositoryGroups);
        Assert.Equal(6, _h.Git.SavedStates.Count);
    }

    [Fact]
    public async Task Adding_to_another_group_moves_the_repository()
    {
        await StartWithAsync(new RepositoryGroup("Home", []), new RepositoryGroup("Work", [Api]));

        var result = await _h.Groups.AddAsync("Home", Api);

        Assert.Equal([Api], result.Groups[0].Paths);
        Assert.Empty(result.Groups[1].Paths);
    }

    [Fact]
    public async Task A_duplicate_name_is_refused_without_saving()
    {
        await StartWithAsync(new RepositoryGroup("Work", [Api]));

        var result = await _h.Groups.CreateAsync(" WORK ", Ledger);

        Assert.True(result.Refused);
        Assert.False(result.Changed);
        Assert.Equal("A group named Work already exists", result.Warning);
        Assert.Empty(_h.Git.SavedStates);
    }

    [Fact]
    public async Task The_limits_are_refused_with_a_message()
    {
        var full = Enumerable.Range(1, RepositoryGroupList.GroupLimit).Select(i => new RepositoryGroup($"G{i:00}", [$@"C:\g{i}"])).ToArray();
        await StartWithAsync(full);

        var groups = await _h.Groups.CreateAsync("More", null);

        Assert.Equal(RepositoryGroupText.TooManyGroups, groups.Warning);
        Assert.True(groups.Refused);
        Assert.Empty(_h.Git.SavedStates);
    }

    [Fact]
    public async Task A_failed_save_leaves_the_groups_unchanged_with_a_warning()
    {
        await StartWithAsync(new RepositoryGroup("Work", [Api]));
        _h.Git.SaveFailure = new IOException("disk full");

        var result = await _h.Groups.RenameAsync("Work", "Clients");

        Assert.False(result.Refused);
        Assert.Contains("Repository groups could not be saved: disk full", result.Warning);
        Assert.Equal("Work", Assert.Single(_h.Groups.Groups).Name);
    }

    [Fact]
    public async Task Missing_folders_are_checked_through_the_locator_and_kept()
    {
        await StartWithAsync(new RepositoryGroup("Work", [Api, Ledger]));
        _h.Git.MissingDirectories.Add(Ledger);

        Assert.True(_h.Groups.IsMissing(Ledger));
        Assert.False(_h.Groups.IsMissing(Api));
        Assert.Equal([Api, Ledger], _h.Groups.Groups.Single().Paths);
    }

    [Fact]
    public async Task Opening_a_repository_keeps_the_open_workflows_groups_current()
    {
        await StartWithAsync();
        await _h.Groups.CreateAsync("Work", Api);

        await _h.OpenAAsync();
        await _h.Open.OpenAsync(Harness.RepoA);

        Assert.Equal("Work", Assert.Single(_h.Open.Groups).Name);
        Assert.Equal(_h.Groups.Groups.Single().Paths, _h.Open.Groups.Single().Paths);
    }

    [Fact]
    public async Task Real_stack_create_add_rename_collapse_then_reload_gives_the_same_groups()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}");
        var api = Directory.CreateDirectory(Path.Combine(directory, "api")).FullName;
        var ledger = Directory.CreateDirectory(Path.Combine(directory, "ledger")).FullName;
        var statePath = Path.Combine(directory, "state", "state.json");
        (RepositoryOpenWorkflow Open, RepositoryGroupsWorkflow Groups) Stack()
        {
            var locator = new GitRepositoryLocator(new GitProcessRunner());
            var preferences = new RepositoryPreferencesService(new JsonAppStateStore(statePath), locator);
            var open = new RepositoryOpenWorkflow(_h.Sessions, preferences);
            return (open, new RepositoryGroupsWorkflow(open, preferences, locator));
        }

        try
        {
            var first = Stack();
            await first.Open.StartAsync();
            Assert.True((await first.Groups.CreateAsync("Work", api)).Changed);
            Assert.True((await first.Groups.AddAsync("Work", ledger)).Changed);
            Assert.True((await first.Groups.RenameAsync("Work", "Clients")).Changed);
            Assert.True((await first.Groups.SetCollapsedAsync("Clients", true)).Changed);

            var second = Stack();
            await second.Open.StartAsync();

            var group = Assert.Single(second.Groups.Groups);
            Assert.Equal(("Clients", true), (group.Name, group.Collapsed));
            Assert.Equal([api, ledger], group.Paths);
            Assert.False(second.Groups.IsMissing(api));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
