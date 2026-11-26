using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The sidebar's worktrees, branches and remotes, and its remembered visibility.</summary>
public sealed class SidebarTests
{
    private readonly Ui _ui = new();

    private static GitBranch Local(string name, bool current = false, string? worktree = null, int ahead = 0, int behind = 0, string? upstream = null) =>
        new(name, "refs/heads/" + name, "1234567890abcdef") { IsCurrent = current, WorktreePath = worktree, Ahead = ahead, Behind = behind, Upstream = upstream };

    private static GitBranch Remote(string name) => new(name, "refs/remotes/" + name, "1234567890abcdef") { IsRemote = true, Remote = name[..name.IndexOf('/')] };

    private async Task OpenAsync(params GitBranch[] branches)
    {
        _ui.H.Git.Branches.AddRange(branches);
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", "origin/main", 2, 0) });
        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Count == branches.Count(branch => !branch.IsRemote));
    }

    private SidebarBranchRow Row(string name) => _ui.SidebarLists.Branches.Single(row => row.Name == name);

    [Fact]
    public async Task The_sidebar_loads_branches_worktrees_and_remotes_without_opening_the_picker()
    {
        await OpenAsync(
            Local("main", current: true, ahead: 2, upstream: "origin/main"),
            Local("topic", ahead: 1, behind: 3, upstream: "origin/topic"),
            Local("fix", worktree: @"C:\repos\b"),
            Remote("origin/main"), Remote("origin/topic"), Remote("upstream/main"));

        Assert.False(_ui.Branches.IsOpen);
        Assert.Equal(["main", "topic", "fix"], _ui.SidebarLists.Branches.Select(row => row.Name));
        Assert.Equal("↑1 ↓3", Row("topic").Badge);
        Assert.Contains("Tracks origin/topic: 1 to push, 3 to pull", Row("topic").Tooltip);
        Assert.Equal(("b", true, false), (Row("fix").WorktreeName, Row("fix").IsHeldElsewhere, Row("fix").CanDelete));
        Assert.Contains("only one worktree at a time", Row("fix").Tooltip);
        Assert.False(Row("main").CanDelete);

        Assert.Equal("↑2", _ui.SidebarLists.AheadText);

        Assert.Equal(["origin", "upstream"], _ui.SidebarLists.Remotes.Select(group => group.Name));
        Assert.Equal(["main", "topic"], _ui.SidebarLists.Remotes[0].Branches.Select(branch => branch.Name));
        Assert.Equal("origin/topic", _ui.SidebarLists.Remotes[0].Branches[1].FullName);
    }

    [Fact]
    public async Task Clicking_a_branch_switches_to_it_opens_the_worktree_holding_it_or_for_the_current_one_opens_the_picker()
    {
        await OpenAsync(Local("main", current: true), Local("topic"), Local("fix", worktree: Harness.RepoB));

        await _ui.SidebarLists.ActivateBranchCommand.ExecuteAsync(Row("topic"));
        Assert.Equal(["topic"], _ui.H.Git.SwitchCalls);

        await _ui.SidebarLists.ActivateBranchCommand.ExecuteAsync(Row("main"));
        Assert.True(_ui.Branches.IsOpen);
        _ui.Branches.IsOpen = false;

        await _ui.SidebarLists.ActivateBranchCommand.ExecuteAsync(Row("fix"));
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);
        Assert.Equal(["topic"], _ui.H.Git.SwitchCalls); // opened, not switched
    }

    [Fact]
    public async Task Deleting_from_the_sidebar_asks_first_then_reloads_its_list()
    {
        await OpenAsync(Local("main", current: true), Local("topic"));

        _ = _ui.Branches.Delete.RequestCommand.ExecuteAsync(Row("topic").Row);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.Equal("git branch -d -- topic", dialog.Command);
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);

        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Count == 1);
        Assert.Equal(["topic"], _ui.H.Git.DeleteCalls);
    }

    [Theory]
    [InlineData(@"C:\src\ledger-service.rounding", @"C:\src\ledger-service.limits", "rounding")]
    [InlineData(@"C:\src\ledger-service", @"C:\src\ledger-service.limits", "ledger-service")]
    [InlineData(@"C:\src\ledger-service.rounding\", @"C:\src\ledger-service", "rounding")]
    [InlineData("/home/me/web-hotfix", "/home/me/web", "web-hotfix")]
    [InlineData(@"D:\other\tool", null, "tool")]
    public void Sibling_worktrees_are_labelled_by_the_part_after_the_clone_name(string path, string? openRoot, string expected) =>
        Assert.Equal(expected, SidebarBranchRow.ShortWorktreeName(path, openRoot));

    [Fact]
    public async Task Remotes_expand_and_collapse()
    {
        await OpenAsync(Local("main", current: true), Remote("origin/main"));
        var origin = Assert.Single(_ui.SidebarLists.Remotes);

        Assert.True(origin.IsExpanded);
        origin.ToggleCommand.Execute(null);
        Assert.False(origin.IsExpanded);
    }

    [Fact]
    public async Task A_hidden_sidebar_reads_nothing_and_catches_up_when_shown_and_the_choice_is_saved()
    {
        _ui.Sidebar.Apply(hidden: true); // as loaded at startup: applied without saving
        Assert.False(_ui.Sidebar.IsVisible);
        Assert.Empty(_ui.H.Git.SavedStates);

        _ui.H.Git.Branches.Add(Local("main", current: true));
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Task.Delay(30);
        Assert.Empty(_ui.SidebarLists.Branches);

        await _ui.Sidebar.ToggleCommand.ExecuteAsync(null);

        Assert.True(_ui.Sidebar.IsVisible);
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Count == 1);
        Assert.False(_ui.H.Git.SavedStates[^1].SidebarHidden);

        await _ui.Sidebar.ToggleCommand.ExecuteAsync(null);
        Assert.True(_ui.H.Git.SavedStates[^1].SidebarHidden);
    }
}
