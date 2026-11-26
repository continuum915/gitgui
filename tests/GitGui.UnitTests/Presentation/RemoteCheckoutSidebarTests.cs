using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The sidebar's REMOTES rows and the palette's remote branches check the branch out.</summary>
public sealed class RemoteCheckoutSidebarTests
{
    private const string Limits = "origin/feature/limits";

    private readonly Ui _ui = new();

    private FakeGit Git => _ui.H.Git;

    private CommandPaletteViewModel Palette => _ui.Palette;

    private static GitBranch Local(string name, bool current = false, string? upstream = null, string? worktree = null) =>
        new(name, "refs/heads/" + name, "1234567890abcdef") { IsCurrent = current, Upstream = upstream, WorktreePath = worktree };

    private static GitBranch Remote(string name, string remote = "origin") =>
        new(name, "refs/remotes/" + name, "abcdef1234567890") { IsRemote = true, Remote = remote };

    private async Task OpenAsync(params GitBranch[] extra)
    {
        Git.Branches.AddRange([Local("main", current: true, upstream: "origin/main"), Remote("origin/main"), Remote(Limits), .. extra]);
        Git.AddRepository(Harness.RepoA, Harness.Status());
        Git.AddRepository(Harness.RepoB, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Ui.UntilAsync(() => _ui.SidebarLists.Remotes.Count > 0);
    }

    private SidebarRemoteBranch Row(string fullName) =>
        _ui.SidebarLists.Remotes.SelectMany(group => group.Branches).Single(row => row.FullName == fullName);

    private IEnumerable<PaletteRow> BranchRows => Palette.Rows.Where(row => row.Item.Section == "Branches");

    private async Task OpenPaletteAsync()
    {
        Palette.IsOpen = true;
        await Ui.UntilAsync(() => BranchRows.Any());
    }

    [Fact]
    public async Task Clicking_a_remote_row_creates_the_tracking_branch_and_switches_to_it()
    {
        await OpenAsync();
        var row = Row(Limits);
        Assert.Equal(("feature/limits", false), (row.Name, row.HasHint)); // the row already says what it creates
        Assert.Contains("as of the last fetch", row.Tooltip);

        await _ui.SidebarLists.CheckOutRemoteCommand.ExecuteAsync(row);

        Assert.Equal([("feature/limits", Limits)], Git.CheckOutRemoteCalls);
        Assert.Equal("Created feature/limits from origin/feature/limits and switched to it", _ui.State.Message);
    }

    [Fact]
    public async Task A_remote_branch_a_local_branch_tracks_switches_to_that_branch()
    {
        await OpenAsync(Local("limits", upstream: Limits));
        var row = Row(Limits);
        Assert.Equal("switches to limits", row.Hint);

        await _ui.SidebarLists.CheckOutRemoteCommand.ExecuteAsync(row);

        Assert.Equal(["limits"], Git.SwitchCalls);
        Assert.Empty(Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task The_remote_branch_of_the_current_branch_opens_the_picker_like_the_current_branchs_row()
    {
        await OpenAsync();
        var row = Row("origin/main");
        Assert.Equal(("checked out as main", true), (row.Hint, row.IsCheckedOut));

        await _ui.SidebarLists.CheckOutRemoteCommand.ExecuteAsync(row);

        Assert.True(_ui.Branches.IsOpen);
        Assert.Empty(Git.SwitchCalls);
        Assert.Empty(Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task A_tracking_branch_held_by_another_worktree_opens_that_worktree()
    {
        await OpenAsync(Local("limits", upstream: Limits, worktree: Harness.RepoB));
        var row = Row(Limits);
        Assert.Equal("open b", row.Hint);

        await _ui.SidebarLists.CheckOutRemoteCommand.ExecuteAsync(row);

        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);
        Assert.Empty(Git.SwitchCalls);
    }

    [Fact]
    public async Task A_taken_name_asks_for_another_one()
    {
        await OpenAsync(Local("feature/limits"));
        var row = Row(Limits);
        Assert.Equal("feature/limits exists · choose a name", row.Hint);

        var run = _ui.SidebarLists.CheckOutRemoteCommand.ExecuteAsync(row);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.Equal("feature/limits-origin", Assert.IsType<RemoteCheckoutForm>(dialog.Body).Name);
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await run;

        Assert.Equal([("feature/limits-origin", Limits)], Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task Remotes_are_grouped_by_the_configured_remote_even_one_with_a_slash()
    {
        Git.Remotes.Add("team/upstream");
        await OpenAsync(Remote("team/upstream/fix/x", remote: "team/upstream"));

        Assert.Equal(["origin", "team/upstream"], _ui.SidebarLists.Remotes.Select(group => group.Name));
        Assert.Equal(["fix/x"], _ui.SidebarLists.Remotes[1].Branches.Select(row => row.Name));
        Assert.Equal("team/upstream/fix/x", Row("team/upstream/fix/x").Target.Remote.Name);
        Assert.Equal("fix/x", Row("team/upstream/fix/x").Target.LocalName);
    }

    [Fact]
    public async Task The_palette_lists_untracked_remote_branches_after_local_ones()
    {
        await OpenAsync(Local("topic"));
        await OpenPaletteAsync();

        Assert.Equal(["main", "topic", Limits], BranchRows.Select(row => row.Label)); // origin/main is tracked by main
        Assert.Equal("remote · creates feature/limits", BranchRows.Single(row => row.Label == Limits).Item.Detail);
    }

    [Fact]
    public async Task Enter_on_a_remote_branch_in_the_palette_checks_it_out()
    {
        await OpenAsync();
        await OpenPaletteAsync();

        Palette.Filter = "feature/limits";
        Assert.Equal(Limits, Palette.Rows.First().Label);
        Palette.RunHighlightedCommand.Execute(null);

        await Ui.UntilAsync(() => Git.CheckOutRemoteCalls.Count == 1);
        Assert.Equal(("feature/limits", Limits), Git.CheckOutRemoteCalls[0]);
    }

    [Fact]
    public async Task On_an_empty_filter_remote_rows_share_the_branch_sections_cap()
    {
        var locals = Enumerable.Range(1, 3).Select(i => Local($"local-{i}"));
        var remotes = Enumerable.Range(1, 4).Select(i => Remote($"origin/remote-{i}"));
        await OpenAsync([.. locals, .. remotes]);
        await OpenPaletteAsync();

        Assert.Equal(["main", "local-1", "local-2", "local-3", Limits], BranchRows.Select(row => row.Label));

        Palette.Filter = "remote-";
        Assert.Equal(4, BranchRows.Count());
    }
}
