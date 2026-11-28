using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The menu bar: its menus, that rows run the existing commands, and what it reads again on open.</summary>
public sealed class MainMenuTests
{
    private readonly Ui _ui = new();

    private MainMenuViewModel Menu => _ui.Shell.Menu;

    private FakeGit Git => _ui.H.Git;

    private MenuEntry Entry(params string[] path) => Menu.Find(path) ?? throw new InvalidOperationException($"No menu entry {string.Join(" > ", path)}");

    private MenuEntry Open(string menu)
    {
        var entry = Entry(menu);
        entry.Refresh();
        return entry;
    }

    [Fact]
    public void The_bar_has_file_edit_view_repository_and_help_with_access_keys()
    {
        Assert.Equal(["_File", "_Edit", "_View", "_Repository", "_Help"], Menu.Menus.Select(menu => menu.Header));
        Assert.Equal(["File", "Edit", "View", "Repository", "Help"], Menu.Menus.Select(menu => menu.Name));

        // Alt+B is Diff/Blame, so no top-level menu may take B.
        Assert.DoesNotContain(Menu.Menus, menu => char.ToUpperInvariant(menu.Header[menu.Header.IndexOf('_') + 1]) == 'B');
    }

    [Fact]
    public void Repository_rows_are_off_and_say_why_until_a_repository_is_open()
    {
        Open("File");
        Open("Repository");

        var terminal = Entry("File", "Open in Terminal");
        Assert.False(terminal.Command!.CanExecute(null));
        Assert.Equal("Open a repository first", terminal.Reason);
        Assert.Equal("Ctrl+Shift+T", terminal.GestureText);
        Assert.False(Entry("Repository", "Refresh").Command!.CanExecute(null));
        Assert.True(Entry("File", "Open repository…").Command!.CanExecute(null));
        Assert.Null(Entry("File", "Open repository…").Reason);
    }

    [Fact]
    public async Task File_rows_run_the_same_commands_as_the_picker_and_shortcuts()
    {
        await _ui.H.OpenAAsync();
        Open("File");

        await RunAsync(Entry("File", "Open in Terminal"));
        await RunAsync(Entry("File", "Open in Explorer"));

        Assert.Equal([Harness.RepoA], _ui.H.Terminal.Opened);
        Assert.Equal([Harness.RepoA], _ui.H.Explorer.Opened);
    }

    [Fact]
    public async Task Open_recent_lists_the_other_recent_repositories_and_opens_one()
    {
        Git.AddRepository(Harness.RepoA, Harness.Status());
        Git.AddRepository(Harness.RepoB, Harness.Status());
        Git.State = new AppState(Harness.RepoA, [Harness.RepoA, Harness.RepoB]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);

        Open("File");
        var recent = Entry("File", "Open recent");
        Assert.True(recent.IsVisible);
        var row = Assert.Single(recent.Items);
        Assert.Equal(Harness.RepoB, row.Name);

        row.Command!.Execute(row.CommandParameter);
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);

        Open("File"); // read again on the next open: now A is the other one
        Assert.Equal([Harness.RepoA], Entry("File", "Open recent").Items.Select(item => item.Name));
    }

    [Fact]
    public void Open_recent_is_hidden_with_no_other_repository()
    {
        Open("File");

        Assert.False(Entry("File", "Open recent").IsVisible);
    }

    [Fact]
    public async Task Rows_are_ignored_while_a_dialog_is_open()
    {
        await _ui.H.OpenAAsync();
        _ = _ui.Overlay.ShowAsync(new DialogViewModel("Busy"));
        Open("File");

        var terminal = Entry("File", "Open in Terminal");
        Assert.False(terminal.Command!.CanExecute(null));
        terminal.Command.Execute(null);

        Assert.Empty(_ui.H.Terminal.Opened);
    }

    [Fact]
    public async Task View_rows_switch_tabs_and_check_the_current_one()
    {
        await _ui.H.OpenAAsync();
        Open("View");
        Assert.True(Entry("View", "Changes").IsChecked);
        Assert.False(Entry("View", "History").IsChecked);

        Entry("View", "History").Command!.Execute(null);
        Open("View");

        Assert.True(_ui.Workspace.IsHistory);
        Assert.True(Entry("View", "History").IsChecked);
        Assert.False(Entry("View", "Changes").IsChecked);
    }

    [Fact]
    public void The_theme_submenu_sets_the_theme_and_checks_it()
    {
        Open("View");
        var dark = Entry("View", "Theme", nameof(ThemePreference.Dark));

        dark.Command!.Execute(null);
        Open("View");

        Assert.Equal(ThemePreference.Dark, _ui.Theme.Preference);
        Assert.True(Entry("View", "Theme", nameof(ThemePreference.Dark)).IsChecked);
        Assert.False(Entry("View", "Theme", nameof(ThemePreference.Light)).IsChecked);
    }

    [Fact]
    public async Task Branch_rows_name_the_current_branch_and_escape_underscores()
    {
        Git.AddRepository(Harness.RepoA, Harness.Status() with { Branch = new GitRepositoryBranchStatus("my_branch", null, 0, 0) });
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        Open("Repository");

        var branch = Entry("Repository", "Branch");
        Assert.Contains(branch.Items, item => item.Header == "Rename my__branch…" && item.Name == "Rename my_branch…");
        Assert.Contains(branch.Items, item => item.Name == "Merge into my_branch…");
    }

    [Fact]
    public async Task Operation_rows_show_only_while_one_is_in_progress()
    {
        await _ui.H.OpenAAsync();
        Open("Repository");
        Assert.False(Entry("Repository", "Commit merge").IsVisible);
        Assert.False(Entry("Repository", "Abort…").IsVisible);

        Git.AddRepository(Harness.RepoA, Harness.Status() with
        {
            InProgressOperation = GitOperationKind.Merge,
            Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "feature" }
        });
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => _ui.Operation.IsVisible);
        Open("Repository");

        Assert.True(Entry("Repository", "Commit merge").IsVisible);
        Assert.True(Entry("Repository", _ui.Operation.AbortLabel).IsVisible);
        Assert.False(Entry("Repository", "Skip this commit…").IsVisible); // merges have no steps
    }

    [Fact]
    public void Edit_rows_act_on_the_text_editor_the_window_supplies()
    {
        var editor = new RecordingEditor { Allowed = [TextEdit.Copy] };
        Menu.TextEditor = editor;
        Open("Edit");

        Assert.False(Entry("Edit", "Paste").Command!.CanExecute(null));
        Entry("Edit", "Copy").Command!.Execute(null);
        Entry("Edit", "Paste").Command!.Execute(null);

        Assert.Equal([TextEdit.Copy], editor.Ran);
    }

    [Fact]
    public void Edit_rows_are_off_without_a_text_box()
    {
        Open("Edit");

        Assert.All(new[] { "Undo", "Redo", "Cut", "Copy", "Paste", "Select all" }, name => Assert.False(Entry("Edit", name).Command!.CanExecute(null)));
        Assert.True(Entry("Edit", "Command palette…").Command!.CanExecute(null));
    }

    [Fact]
    public void Exit_asks_the_window_to_close()
    {
        var asked = 0;
        Menu.ExitRequested += (_, _) => asked++;

        Entry("File", "Exit").Command!.Execute(null);

        Assert.Equal(1, asked);
    }

    [Fact]
    public void Help_opens_the_keyboard_shortcuts_and_about_dialogs()
    {
        Entry("Help", "Keyboard shortcuts…").Command!.Execute(null);
        var shortcuts = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.Equal("Keyboard shortcuts", shortcuts.Title);
        var body = Assert.IsType<ShortcutsBody>(shortcuts.Body);
        Assert.Contains(body.Groups.SelectMany(group => group.Rows), row => row.Keys == "Ctrl+Shift+T");
        shortcuts.Close(null);

        Entry("Help", $"About {HelpViewModel.AppName}").Command!.Execute(null);
        var about = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        var rows = Assert.IsType<AboutBody>(about.Body).Rows;
        Assert.Equal(["Version", "Git", ".NET", "System"], rows.Select(row => row.Label));
        Assert.Equal("Shown once a repository is open", rows[1].Value);
    }

    [Fact]
    public void F1_and_the_palette_open_the_shortcuts()
    {
        _ui.Shell.Shortcuts.ShowShortcuts.Execute(null);
        Assert.Equal("Keyboard shortcuts", _ui.Overlay.Dialog?.Title);
        _ui.Overlay.Dialog!.Close(null);

        _ui.Palette.IsOpen = true;
        _ui.Palette.Filter = "hotkeys";
        _ui.Palette.RunHighlightedCommand.Execute(null);

        Assert.Equal("Keyboard shortcuts", _ui.Overlay.Dialog?.Title);
    }

    private static async Task RunAsync(MenuEntry entry)
    {
        Assert.True(entry.Command!.CanExecute(entry.CommandParameter));
        entry.Command.Execute(entry.CommandParameter);
        await Task.Yield();
    }

    private sealed class RecordingEditor : ITextEditor
    {
        public IReadOnlyList<TextEdit> Allowed { get; init; } = [];

        public List<TextEdit> Ran { get; } = [];

        public bool CanRun(TextEdit edit) => Allowed.Contains(edit);

        public void Run(TextEdit edit) => Ran.Add(edit);
    }
}
