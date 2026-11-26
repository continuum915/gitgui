using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Group sections in the repository menu, and recents without grouped clones.</summary>
public sealed class RepositoryGroupsMenuTests
{
    private const string Main = @"C:\src\ledger";
    private const string Limits = @"C:\src\ledger.limits";
    private const string Web = @"C:\src\web";
    private const string WebDocs = @"C:\src\web.docs";
    private const string Tools = @"C:\src\tools";
    private const string Gone = @"C:\src\gone";

    private readonly Ui _ui = new();

    private async Task StartAsync(params RepositoryGroup[] groups)
    {
        _ui.H.Worktrees.Arrange(Main, "main", FakeWorktrees.Make(Limits, "feature/limits"));
        _ui.H.Worktrees.OtherClones.Add([FakeWorktrees.Make(Web, "main", main: true), FakeWorktrees.Make(WebDocs, "docs")]);
        foreach (var path in new[] { Main, Limits, Web, WebDocs, Tools })
        {
            _ui.H.Git.AddRepository(path, Harness.Status());
        }

        _ui.H.Git.State = new AppState(Main, [Main, WebDocs, Limits, Web, Tools]) { RepositoryGroups = groups };
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Worktrees.Rows.Count == 2);
        _ui.Picker.IsOpen = true;
    }

    private RepositoryGroupSection Section(string name) => _ui.Groups.Sections.Single(section => section.Name == name);

    [Fact]
    public void Fold_leaves_out_grouped_clones_and_the_open_clone()
    {
        var clones = new RecentClones();
        clones.Learn(WebDocs, Web);

        var rows = clones.Fold([Main, WebDocs, Tools, Web], Main, [], grouped: [Web]);

        Assert.Equal([Tools], rows.Select(row => row.Path));
        Assert.Equal([WebDocs, Tools], clones.Fold([Main, WebDocs, Tools], Main, []).Select(row => row.Path));
    }

    [Fact]
    public async Task With_no_groups_the_menu_shows_recents_as_before()
    {
        await StartAsync();

        Assert.False(_ui.Groups.HasGroups);
        await Ui.UntilAsync(() => _ui.Picker.Lists.Recents.Count == 2);
        Assert.Equal([WebDocs, Tools], _ui.Picker.Lists.Recents.Select(row => row.Path));
    }

    [Fact]
    public async Task Groups_are_sections_sorted_by_name_and_recents_leave_out_grouped_clones()
    {
        await StartAsync(new RepositoryGroup("Work", [Web, Gone]), new RepositoryGroup("Home", [Tools]) { Collapsed = true });
        _ui.H.Git.MissingDirectories.Add(Gone);
        _ui.Picker.Lists.Update();

        Assert.Equal(["Home", "Work"], _ui.Groups.Sections.Select(section => section.Name));
        Assert.Equal(("1", true, false), (Section("Home").Count, Section("Home").Collapsed, Section("Home").IsExpanded));
        Assert.Equal(["gone", "web"], Section("Work").Members.Select(member => member.Name));
        var gone = Section("Work").Members[0];
        Assert.Equal((true, false, "Work"), (gone.IsMissing, gone.IsOpen, gone.Group));

        // web.docs is a worktree of the grouped web clone, tools is grouped itself: nothing recent is left.
        await Ui.UntilAsync(() => _ui.Picker.Lists.Recents.Count == 0);
        Assert.False(_ui.Picker.Lists.HasRecents);
    }

    [Fact]
    public async Task The_open_clone_is_marked_in_place_and_groups_do_not_reshuffle_on_switch()
    {
        await StartAsync(new RepositoryGroup("Work", [Main, Tools]));

        Assert.Equal([(Main, true), (Tools, false)], Section("Work").Members.Select(member => (member.Path, member.IsOpen)));
        Assert.False(Section("Work").Members[0].ShowsFolderIcon);

        await _ui.Bar.OpenRecentCommand.ExecuteAsync(Tools);
        await Ui.UntilAsync(() => Section("Work").Members[1].IsOpen);

        Assert.Equal([(Main, false), (Tools, true)], Section("Work").Members.Select(member => (member.Path, member.IsOpen)));
    }

    [Fact]
    public async Task A_member_opens_and_closes_the_menu()
    {
        await StartAsync(new RepositoryGroup("Work", [Tools]));

        await _ui.Groups.OpenCommand.ExecuteAsync(Section("Work").Members[0]);

        Assert.False(_ui.Picker.IsOpen);
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Tools);
    }

    [Fact]
    public async Task Clicking_a_header_toggles_collapsed_and_saves_it()
    {
        await StartAsync(new RepositoryGroup("Work", [Tools]));

        await _ui.Groups.ToggleCommand.ExecuteAsync(Section("Work"));

        Assert.True(Section("Work").Collapsed);
        Assert.True(_ui.H.Git.SavedStates[^1].RepositoryGroups.Single().Collapsed);

        await _ui.Groups.ToggleCommand.ExecuteAsync(Section("Work"));
        Assert.False(_ui.H.Git.SavedStates[^1].RepositoryGroups.Single().Collapsed);
    }

    [Fact]
    public async Task A_missing_member_offers_remove_from_group_and_cancel_keeps_it()
    {
        await StartAsync(new RepositoryGroup("Work", [Gone, Tools]));
        _ui.H.Git.MissingDirectories.Add(Gone);
        _ui.Picker.Lists.Update();

        var opening = _ui.Groups.OpenCommand.ExecuteAsync(Section("Work").Members[0]);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var dialog = _ui.Overlay.Dialog!;
        Assert.Equal(@"C:\src\gone was not found.", dialog.Title);
        Assert.Equal(["Cancel", "Remove from group"], dialog.Buttons.Select(button => button.Label));
        Assert.False(_ui.Picker.IsOpen);
        dialog.Close("cancel");
        await opening;
        Assert.Equal(2, Section("Work").Members.Count);

        opening = _ui.Groups.OpenCommand.ExecuteAsync(Section("Work").Members[0]);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        _ui.Overlay.Dialog!.Close(RepositoryGroupsViewModel.RemoveResult);
        await opening;

        Assert.Equal([Tools], Section("Work").Members.Select(member => member.Path));
        Assert.Equal([Tools], _ui.H.Git.SavedStates[^1].RepositoryGroups.Single().Paths);
        Assert.NotEqual(@"C:\src\gone", _ui.Bar.ActiveRoot);
    }

    [Fact]
    public async Task Removing_a_group_member_puts_a_recent_clone_back_in_recents()
    {
        await StartAsync(new RepositoryGroup("Work", [Tools]));
        await Ui.UntilAsync(() => _ui.Picker.Lists.Recents.Count == 1);

        await _ui.Groups.ApplyAsync(_ui.H.Groups.RemoveAsync(Tools));

        Assert.Equal([WebDocs, Tools], _ui.Picker.Lists.Recents.Select(row => row.Path));
    }
}
