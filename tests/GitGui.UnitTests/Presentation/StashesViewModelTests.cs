using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The sidebar's STASHES list.</summary>
public sealed class StashesViewModelTests
{
    private readonly Ui _ui = new();

    private StashesViewModel Stashes => _ui.Stashes;

    [Fact]
    public async Task Opening_a_repository_lists_its_stashes_newest_first()
    {
        _ui.H.Stash.Add(
            FakeStash.Make("older", date: DateTimeOffset.Now.AddDays(-3)),
            FakeStash.Make("WIP on main", date: DateTimeOffset.Now.AddMinutes(-5)));

        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Stashes.Count == 2);

        Assert.Equal(["WIP on main", "older"], Stashes.Rows.Select(row => row.Message));
        Assert.Equal(("5m", "main"), (Stashes.Rows[0].Age, Stashes.Rows[0].Branch));
        Assert.Equal("3d", Stashes.Rows[1].Age);
        Assert.StartsWith("stash@{0} · on main · ", Stashes.Rows[0].Tooltip);
        Assert.False(Stashes.HasNote);
    }

    [Fact]
    public async Task No_stashes_says_so_and_no_repository_says_nothing()
    {
        Assert.False(Stashes.HasNote);

        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Stashes.HasNote);

        Assert.Equal("No stashes", Stashes.Note);
        Assert.Empty(Stashes.Rows);
    }

    [Fact]
    public async Task Discard_backups_are_marked_and_have_no_branch()
    {
        _ui.H.Stash.Add(FakeStash.Make(GitStash.BackupMessage, branch: null));

        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Stashes.Count == 1);

        var row = Stashes.Rows.Single();
        Assert.True(row.IsBackup);
        Assert.False(row.HasBranch);
    }

    [Fact]
    public async Task The_list_follows_the_repository_and_reload_reads_it_again()
    {
        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Stashes.HasNote);
        var reads = _ui.H.Stash.ListCalls;

        _ui.H.Stash.Add(FakeStash.Make("made in a terminal"));
        await _ui.H.Sessions.RefreshAsync(); // same status: the snapshot does not change, so no read
        Assert.Equal(reads, _ui.H.Stash.ListCalls);

        Stashes.Reload();
        await Ui.UntilAsync(() => Stashes.Count == 1);
        Assert.False(Stashes.HasNote);

        _ui.H.Stash.Stashes.Clear();
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt")); // a new snapshot reloads
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => Stashes.Count == 0);
    }

    [Fact]
    public async Task A_failed_read_is_shown_in_the_section()
    {
        _ui.H.Stash.ListFailure = new InvalidOperationException("disk on fire");

        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Stashes.HasNote);

        Assert.Equal("Could not read the stashes: disk on fire", Stashes.Note);
    }

    [Fact]
    public async Task Nothing_is_read_while_the_sidebar_is_hidden_and_showing_it_catches_up()
    {
        _ui.SidebarLists.IsActive = false;
        _ui.H.Stash.Add(FakeStash.Make("hidden"));

        await _ui.H.OpenAAsync();
        Assert.Equal(0, _ui.H.Stash.ListCalls);

        _ui.SidebarLists.IsActive = true;
        await Ui.UntilAsync(() => Stashes.Count == 1);
    }
}
