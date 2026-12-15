using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>
/// The repository list: groups first, then one Recent row per clone, worktrees folded underneath, a filter over names, folders,
/// worktrees and branches, and a remembered mode.
/// </summary>
public sealed class RepositoryListTests
{
    private const string Main = @"C:\src\ledger";
    private const string Limits = @"C:\src\ledger.limits";
    private const string Web = @"C:\src\web";
    private const string WebDocs = @"C:\src\web.docs";
    private const string Tools = @"C:\src\tools";
    private const string Gone = @"C:\src\gone";

    private readonly Ui _ui = new();

    private RepositoryListViewModel List => _ui.Repositories;

    private async Task StartAsync(params RepositoryGroup[] groups)
    {
        _ui.H.Worktrees.Arrange(Main, "main", FakeWorktrees.Make(Limits, "feature/limits"));
        _ui.H.Worktrees.OtherClones.Add([FakeWorktrees.Make(Web, "main", main: true), FakeWorktrees.Make(WebDocs, "docs/refresh")]);
        foreach (var path in new[] { Main, Limits, Web, WebDocs, Tools })
        {
            _ui.H.Git.AddRepository(path, Harness.Status());
        }

        _ui.H.Git.State = new AppState(Main, [Main, WebDocs, Limits, Web, Tools]) { RepositoryGroups = groups };
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Worktrees.Rows.Count == 2);

        // Other clones' worktrees are read in the background: web shows its two once that is done.
        await Ui.UntilAsync(() => Clone("web") is { WorktreeCount: 2 });
    }

    private RepositoryListClone? Clone(string name) => List.Sections.SelectMany(section => section.Clones).FirstOrDefault(clone => clone.Name == name);

    [Fact]
    public async Task Recent_lists_each_clone_once_with_the_open_clone_marked_and_its_worktrees_folded()
    {
        await StartAsync();

        var recent = Assert.Single(List.Sections);
        Assert.Equal("Recent", recent.Name);
        Assert.Equal(["ledger", "web", "tools"], recent.Clones.Select(clone => clone.Name));
        var ledger = recent.Clones[0];
        Assert.Equal((true, 0, 2, false, true), (ledger.IsOpen, ledger.Color, ledger.WorktreeCount, ledger.IsExpanded, ledger.IsSelected));
        Assert.Equal(WebDocs, Clone("web")!.Path); // the clone's most recent path is what a click opens
        Assert.Equal("3", List.CountText);
        Assert.Equal(3, List.Rail.Count);
    }

    [Fact]
    public async Task Unfolding_a_clone_shows_its_worktrees_and_the_open_one()
    {
        await StartAsync();

        List.ToggleCloneCommand.Execute(Clone("ledger"));

        var ledger = Clone("ledger")!;
        Assert.True(ledger.IsExpanded);
        Assert.Equal([("ledger", true), ("limits", false)], ledger.Worktrees.Select(worktree => (worktree.Name, worktree.IsOpen)));
        Assert.True(ledger.Worktrees[0].IsMain);
        Assert.False(ledger.IsSelected);
    }

    [Fact]
    public async Task A_worktree_of_another_clone_opens_in_this_window()
    {
        await StartAsync();
        List.ToggleCloneCommand.Execute(Clone("web"));

        await List.OpenWorktreeCommand.ExecuteAsync(Clone("web")!.Worktrees.Single(worktree => worktree.Branch == "docs/refresh"));

        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == WebDocs);
        await Ui.UntilAsync(() => Clone("web") is { IsOpen: true });
    }

    [Fact]
    public async Task Clicking_the_open_clone_unfolds_it_instead_of_reopening_it()
    {
        await StartAsync();

        await List.OpenCloneCommand.ExecuteAsync(Clone("ledger"));

        Assert.True(Clone("ledger")!.IsExpanded);
        Assert.Equal(Main, _ui.Bar.ActiveRoot);
    }

    [Fact]
    public async Task The_filter_finds_a_branch_and_unfolds_its_clone_to_show_only_that_worktree()
    {
        await StartAsync();

        List.Filter = "refresh";

        var web = Assert.Single(Assert.Single(List.Sections).Clones);
        Assert.Equal("web", web.Name);
        Assert.True(web.IsExpanded);
        var worktree = Assert.Single(web.Worktrees);
        Assert.Equal("docs/refresh", worktree.Branch);
        Assert.Equal(5, worktree.BranchMatch.Single().Start);
        Assert.Equal("1 of 3", List.CountText);
    }

    [Fact]
    public async Task A_name_match_keeps_the_clone_folded_and_highlights_the_name()
    {
        await StartAsync();

        List.Filter = "LED";

        var ledger = Assert.Single(Assert.Single(List.Sections).Clones);
        Assert.False(ledger.IsExpanded);
        Assert.Equal((0, 3), (ledger.NameMatch.Single().Start, ledger.NameMatch.Single().Length));
    }

    [Fact]
    public async Task A_filter_with_no_match_says_so_and_clearing_it_brings_everything_back()
    {
        await StartAsync();

        List.Filter = "nothing-like-this";

        Assert.True(List.NoMatches);
        Assert.Equal("No repositories match \u201cnothing-like-this\u201d", List.NoMatchesText);
        Assert.True(List.ClearFilterCommand.CanExecute(null));

        List.ClearFilterCommand.Execute(null);

        Assert.False(List.NoMatches);
        Assert.Equal(3, Assert.Single(List.Sections).Clones.Count);
        Assert.False(List.ClearFilterCommand.CanExecute(null));
    }

    [Fact]
    public async Task Groups_come_first_and_their_clones_leave_Recent()
    {
        await StartAsync(new RepositoryGroup("Clients", [Web, Gone]));
        _ui.H.Git.MissingDirectories.Add(Gone);
        _ui.MenuLists.Update();

        Assert.Equal(["Clients", "Recent"], List.Sections.Select(section => section.Name));
        Assert.Equal(["gone", "web"], List.Sections[0].Clones.Select(clone => clone.Name)); // groups keep their members sorted
        Assert.Equal(["ledger", "tools"], List.Sections[1].Clones.Select(clone => clone.Name));
        Assert.True(Clone("gone")!.IsMissing);
        Assert.Equal([false, false, true, false], List.Rail.Select(item => item.StartsSection));
    }

    [Fact]
    public async Task Folding_a_group_is_saved_and_filtering_shows_its_matches_anyway()
    {
        await StartAsync(new RepositoryGroup("Clients", [Web]));

        await List.ToggleSectionCommand.ExecuteAsync(List.Sections[0]);

        await Ui.UntilAsync(() => List.Sections[0].Collapsed);
        Assert.True(_ui.H.Git.SavedStates[^1].RepositoryGroups.Single().Collapsed);

        List.Filter = "web";

        Assert.False(Assert.Single(List.Sections).Collapsed);
    }

    [Fact]
    public async Task The_mode_is_saved_in_settings_and_applied_at_startup_without_saving()
    {
        await StartAsync();
        var saves = _ui.H.Git.SavedStates.Count;

        List.Mode.Apply(RepositoryListMode.Rail);

        Assert.Equal((true, false, true), (List.Mode.IsRail, List.Mode.IsExpanded, List.Mode.IsShown));
        Assert.Equal(saves, _ui.H.Git.SavedStates.Count);

        await List.Mode.ToggleCommand.ExecuteAsync(null);

        Assert.False(List.Mode.IsShown);
        Assert.Equal(RepositoryListMode.Hidden, _ui.H.Git.SavedStates[^1].Settings!.RepositoryList);

        await List.Mode.ToggleCommand.ExecuteAsync(null);

        Assert.True(List.Mode.IsExpanded);
        Assert.Equal(RepositoryListMode.Expanded, _ui.H.Git.SavedStates[^1].Settings!.RepositoryList);
    }

    [Fact]
    public async Task Filtering_from_the_rail_expands_the_list_and_asks_for_focus()
    {
        await StartAsync();
        await List.Mode.CollapseCommand.ExecuteAsync(null);
        var asked = 0;
        List.FocusFilterRequested += (_, _) => asked++;

        await List.FocusFilterCommand.ExecuteAsync(null);

        Assert.True(List.Mode.IsExpanded);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void Initials_take_the_first_letters_of_the_words_or_the_first_two_letters()
    {
        Assert.Equal("LS", new RepositoryListClone("k", "p", "ledger-service").Initials);
        Assert.Equal("DE", new RepositoryListClone("k", "p", "dev").Initials);
        Assert.Equal("X", new RepositoryListClone("k", "p", "x").Initials);
    }

    private static string[] Headers(IEnumerable<RepositoryGroupMenuItem> menu) => menu.Select(item => item.Header).ToArray();

    [Fact]
    public async Task The_open_clone_menu_offers_folder_worktree_and_group_actions()
    {
        await StartAsync();

        var menu = Clone("ledger")!.Menu;

        Assert.Equal(["Open in Explorer", "Open in Terminal", "Copy path", "-", "Add worktree…", "-"], Headers(menu).Take(6));
        Assert.Contains(menu, item => item.Header.StartsWith("Add to group", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_open_clone_worktree_can_be_compared_and_removed_but_another_clones_only_opened()
    {
        await StartAsync();
        _ui.Shell.Sidebar.Repositories.Menus.CompareWithWorktree = _ui.Compare.Sides.CompareWithWorktreeCommand;
        List.ToggleCloneCommand.Execute(Clone("ledger"));
        List.ToggleCloneCommand.Execute(Clone("web"));

        var limits = Clone("ledger")!.Worktrees.Single(worktree => worktree.Name == "limits");
        var docs = Clone("web")!.Worktrees.Single(worktree => worktree.Branch == "docs/refresh");

        Assert.Equal(["Open", "Open in Explorer", "Open in Terminal", "Copy path", "-", "Compare with this worktree", "Remove worktree…"], Headers(limits.Menu));
        Assert.Equal(["Open", "Open in Explorer", "Open in Terminal", "Copy path"], Headers(docs.Menu));
        Assert.Equal((true, true), (limits.ShowsCompare, limits.ShowsRemove));
        Assert.Equal((false, false), (docs.ShowsCompare, docs.ShowsRemove));
    }

    [Fact]
    public async Task Open_in_Explorer_and_Copy_path_use_the_rows_own_folder()
    {
        await StartAsync();
        string? copied = null;
        List.Menus.CopyText = text =>
        {
            copied = text;
            return Task.CompletedTask;
        };

        var web = Clone("web")!.Menu;
        await ((GitGui.App.Commands.AsyncActionCommand)web.Single(item => item.Header == "Open in Explorer").Command!).ExecuteAsync(web.Single(item => item.Header == "Open in Explorer").Parameter);
        web.Single(item => item.Header == "Copy path").Command!.Execute(web.Single(item => item.Header == "Copy path").Parameter);

        Assert.Equal([Web], _ui.H.Explorer.Opened);
        await Ui.UntilAsync(() => copied == Web);
    }
}
