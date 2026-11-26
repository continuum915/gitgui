using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Row menus, the group dialogs, and the palette's groups section and commands.</summary>
public sealed class RepositoryGroupEditTests
{
    private const string Main = @"C:\src\ledger";
    private const string Limits = @"C:\src\ledger.limits";
    private const string Web = @"C:\src\web";
    private const string WebDocs = @"C:\src\web.docs";
    private const string Tools = @"C:\src\tools";
    private const string Gone = @"C:\src\gone";

    private readonly Ui _ui = new();

    private RepositoryGroupEditViewModel Edit => _ui.Groups.Edit;

    private IReadOnlyList<RepositoryGroup> Saved => _ui.H.Git.SavedStates[^1].RepositoryGroups;

    private async Task StartAsync(params RepositoryGroup[] groups)
    {
        _ui.H.Worktrees.Arrange(Main, "main", FakeWorktrees.Make(Limits, "feature/limits"));
        _ui.H.Worktrees.OtherClones.Add([FakeWorktrees.Make(Web, "main", main: true), FakeWorktrees.Make(WebDocs, "docs")]);
        foreach (var path in new[] { Main, Limits, Web, WebDocs, Tools })
        {
            _ui.H.Git.AddRepository(path, Harness.Status());
        }

        _ui.H.Git.State = new AppState(Limits, [Limits, WebDocs, Tools]) { RepositoryGroups = groups };
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Worktrees.Rows.Count == 2);
        _ui.Picker.IsOpen = true;
    }

    private async Task<DialogViewModel> DialogAsync(Task running)
    {
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null || running.IsCompleted);
        return _ui.Overlay.Dialog ?? throw new InvalidOperationException("No dialog was shown.");
    }

    private RepositoryGroupSection Section(string name) => _ui.Groups.Sections.Single(section => section.Name == name);

    [Fact]
    public async Task A_recent_row_offers_add_to_each_group_and_a_member_offers_move_and_remove()
    {
        await StartAsync(new RepositoryGroup("Home", []), new RepositoryGroup("Work", [Tools]));
        await Ui.UntilAsync(() => _ui.Picker.Lists.Recents.Count == 1);

        var recent = _ui.Picker.Lists.Recents.Single().Menu;
        Assert.Equal(["Add to group"], recent.Select(item => item.Header));
        Assert.Equal(["Home", "Work", "New group…"], recent[0].Items!.Select(item => item.Header));
        Assert.Equal(["Add to Home", "Add to Work", "Add to a new group"], recent[0].Items!.Select(item => item.AutomationName));

        var member = Section("Work").Members.Single().Menu;
        Assert.Equal(["Move to group", "Remove from group"], member.Select(item => item.Header));
        Assert.Equal(["Home", "New group…"], member[0].Items!.Select(item => item.Header));
    }

    [Fact]
    public async Task Adding_a_recent_worktree_stores_its_clone_and_toasts()
    {
        await StartAsync(new RepositoryGroup("Work", []));
        await Ui.UntilAsync(() => _ui.Picker.Lists.Recents.Any(row => row.Path == WebDocs));

        var add = _ui.Picker.Lists.Recents.Single(row => row.Path == WebDocs).Menu[0].Items![0];
        await Edit.AddToCommand.ExecuteAsync(add.Parameter);

        Assert.Equal([Web], Saved.Single().Paths);
        Assert.Equal("Added web to Work.", _ui.State.Message);
        Assert.DoesNotContain(_ui.Picker.Lists.Recents, row => row.Path == WebDocs);
    }

    [Fact]
    public async Task The_clone_is_the_open_clones_main_worktree_or_the_path_itself_when_git_cannot_say()
    {
        await StartAsync();

        Assert.Equal(Main, await Edit.CloneOfAsync(Limits));
        Assert.Equal(Web, await Edit.CloneOfAsync(WebDocs));

        _ui.H.Worktrees.ListHook = _ => throw new InvalidOperationException("not a git repository");
        Assert.Equal(WebDocs, await Edit.CloneOfAsync(WebDocs));
    }

    [Fact]
    public async Task Moving_a_member_and_removing_it_need_no_dialog()
    {
        await StartAsync(new RepositoryGroup("Home", []), new RepositoryGroup("Work", [Tools]));

        await Edit.AddToCommand.ExecuteAsync(Section("Work").Members.Single().Menu[0].Items![0].Parameter);
        Assert.Equal([[Tools], []], Saved.Select(group => group.Paths.ToArray()));
        Assert.Equal("Moved tools to Home.", _ui.State.Message);

        await Edit.RemoveCommand.ExecuteAsync(Section("Home").Members.Single().Menu[1].Parameter);
        Assert.Null(_ui.Overlay.Dialog);
        Assert.Empty(Saved[0].Paths);
        Assert.Equal("Removed tools from Home.", _ui.State.Message);
    }

    [Fact]
    public async Task New_group_from_a_row_asks_for_a_name_and_refuses_one_in_use()
    {
        await StartAsync(new RepositoryGroup("Work", []));
        await Ui.UntilAsync(() => _ui.Picker.Lists.Recents.Any(row => row.Path == Tools));
        var newGroup = _ui.Picker.Lists.Recents.Single(row => row.Path == Tools).Menu[0].Items![^1];

        var running = Edit.AddToCommand.ExecuteAsync(newGroup.Parameter);
        var dialog = await DialogAsync(running);
        var form = Assert.IsType<RepositoryGroupForm>(dialog.Body);

        Assert.Equal("New repository group", dialog.Title);
        Assert.False(form.ShowsChoices);
        Assert.True(form.IsNaming);
        Assert.False(form.CanSave);
        Assert.Null(form.Problem); // an empty box only disables saving
        Assert.False(_ui.Picker.IsOpen);

        form.Name = " work ";
        Assert.Equal("A group named Work already exists", form.Problem);
        Assert.False(form.CanSave);

        form.Name = "Tools";
        form.SubmitCommand.Execute(null);
        await running;

        Assert.Equal(["Tools", "Work"], Saved.Select(group => group.Name));
        Assert.Equal([Tools], Saved[0].Paths);
        Assert.Equal("Added tools to Tools.", _ui.State.Message);
    }

    [Fact]
    public async Task Adding_the_open_repository_offers_the_groups_then_new_group()
    {
        await StartAsync(new RepositoryGroup("Home", [Main]), new RepositoryGroup("Work", []));
        Assert.Equal("Add ledger to group…", Edit.AddOpenLabel);

        var running = Edit.AddOpenCommand.ExecuteAsync(null);
        var dialog = await DialogAsync(running);
        var form = (RepositoryGroupForm)dialog.Body!;

        Assert.Equal("Add ledger to a group", dialog.Title);
        Assert.Equal(@"C:\src\ledger is in Home now; adding it to another group moves it.", dialog.Subtitle);
        Assert.Equal(["Home", "Work", "New group…"], form.Choices);
        Assert.Equal(("Home", false, true), (form.Choice, form.IsNaming, form.CanSave));

        form.Choice = RepositoryGroupForm.NewGroupChoice;
        Assert.True(form.IsNaming);
        Assert.False(form.CanSave);
        form.Name = "Clients";
        Assert.True(form.CanSave);
        dialog.Close(DialogViewModel.Confirmed);
        await running;

        Assert.Equal(["Clients", "Home", "Work"], Saved.Select(group => group.Name));
        Assert.Equal([Main], Saved[0].Paths);
        Assert.Empty(Saved[1].Paths);
    }

    [Fact]
    public async Task Rename_prefills_the_name_and_delete_asks_with_a_normal_confirmation()
    {
        await StartAsync(new RepositoryGroup("Home", []), new RepositoryGroup("Work", [Tools, Web]));

        var renaming = Edit.RenameCommand.ExecuteAsync(Section("Work"));
        var dialog = await DialogAsync(renaming);
        var form = (RepositoryGroupForm)dialog.Body!;
        Assert.Equal(("Rename group Work", "Work", false), (dialog.Title, form.Name, form.CanSave));
        form.Name = "home";
        Assert.Equal("A group named Home already exists", form.Problem);
        form.Name = "Clients";
        dialog.Close(DialogViewModel.Confirmed);
        await renaming;
        Assert.Equal(["Clients", "Home"], Saved.Select(group => group.Name));
        Assert.Equal("Renamed group Work to Clients.", _ui.State.Message);

        var deleting = Edit.DeleteCommand.ExecuteAsync(Section("Clients"));
        dialog = await DialogAsync(deleting);
        Assert.Equal(("Delete group Clients?", "Its 2 repositories are not changed on disk."), (dialog.Title, dialog.Subtitle));
        Assert.True(dialog.IsInfo);
        Assert.Equal(["Cancel", "Delete group"], dialog.Buttons.Select(button => button.Label));
        dialog.Close(DialogViewModel.Confirmed);
        await deleting;
        Assert.Equal(["Home"], Saved.Select(group => group.Name));
    }

    [Theory]
    [InlineData(0, "It has no repositories.")]
    [InlineData(1, "Its repository is not changed on disk.")]
    [InlineData(4, "Its 4 repositories are not changed on disk.")]
    public void The_delete_subtitle_counts_the_repositories(int count, string text) =>
        Assert.Equal(text, RepositoryGroupEditViewModel.DeleteSubtitle(count));

    [Fact]
    public async Task The_palette_lists_grouped_repositories_by_group_name_and_dims_missing_ones()
    {
        await StartAsync(new RepositoryGroup("Work", [Tools, Gone]));
        _ui.H.Git.MissingDirectories.Add(Gone);
        _ui.Picker.Lists.Update();

        var rows = PaletteSources.Groups(_ui.Groups).ToArray();
        Assert.Equal(["gone", "tools"], rows.Select(row => row.Label));
        Assert.Equal(@"Work · C:\src\tools", rows[1].Detail);
        Assert.Equal(["Work", Tools], rows[1].Aliases);
        Assert.False(rows[0].Command.CanExecute(rows[0].Parameter));
        Assert.Equal("Folder not found", rows[0].Reason!());
        Assert.True(rows[1].Command.CanExecute(rows[1].Parameter));

        _ui.Palette.IsOpen = true;
        _ui.Palette.Filter = "work";
        var section = _ui.Palette.Rows.Where(row => row.Item.Section == "Repository groups").ToArray();
        Assert.Equal(["gone", "tools"], section.Select(row => row.Label));
        Assert.False(section[0].IsEnabled);
        Assert.Equal("Folder not found", section[0].Tooltip);

        _ui.Palette.RunCommand.Execute(section[1]);
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Tools);
    }

    [Fact]
    public async Task Palette_recents_are_the_menus_folded_list_without_grouped_clones()
    {
        await StartAsync(new RepositoryGroup("Work", [Tools]));
        await Ui.UntilAsync(() => _ui.Picker.Lists.Recents.Count == 1);

        Assert.Equal([WebDocs], PaletteSources.Recents(_ui.Picker.Lists).Select(item => item.Detail));
    }

    [Fact]
    public async Task The_palette_commands_add_the_open_repository_and_are_dimmed_without_one()
    {
        _ui.H.Git.State = new AppState(null, []);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        var commands = PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace).ToArray();

        var add = commands.Single(item => item.Label == "Add to group…");
        Assert.False(add.Command.CanExecute(add.Parameter));
        Assert.Equal("No repository open", add.Reason!());
        var create = commands.Single(item => item.Label == "New repository group…");
        Assert.True(create.Command.CanExecute(create.Parameter));

        var running = Edit.NewGroupCommand.ExecuteAsync(null);
        var dialog = await DialogAsync(running);
        Assert.Equal("An empty group. Add repositories to it from the Repository menu.", dialog.Subtitle);
        ((RepositoryGroupForm)dialog.Body!).Name = "Later";
        dialog.Close(DialogViewModel.Confirmed);
        await running;
        Assert.Equal("Later", Saved.Single().Name);
        Assert.Empty(Saved.Single().Paths);
    }
}
