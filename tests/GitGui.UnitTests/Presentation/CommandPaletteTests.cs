using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The palette's filter, keyboard model and the Commands section.</summary>
public sealed class CommandPaletteTests
{
    private readonly Ui _ui = new();

    private CommandPaletteViewModel Palette => _ui.Palette;

    private PaletteRow Row(string label) => Palette.Rows.Single(row => row.Label == label);

    private PaletteRow Highlighted => Palette.Rows.Single(row => row.IsHighlighted);

    [Fact]
    public void Opening_lists_the_commands_under_a_header_with_an_empty_filter()
    {
        Palette.Filter = "stale";
        Palette.OpenCommand.Execute(null);

        Assert.True(Palette.IsOpen);
        Assert.Equal(string.Empty, Palette.Filter);
        Assert.Equal("COMMANDS", Assert.IsType<PaletteHeader>(Palette.Entries[0]).Caption);
        Assert.Equal("Fetch", Palette.Rows[0].Label);
        Assert.Equal(PaletteSources.CommandsEmptyFilterLimit, Palette.Rows.Count(row => row.Item.Section == "Commands"));
        Assert.Equal("F5", Row("Refresh").Item.Shortcut);

        Palette.Filter = "theme"; // typing reaches the commands past the cap
        Assert.Contains(Palette.Rows, row => row.Label == "Theme: Dark");
        Palette.Filter = "check";
        Assert.DoesNotContain(Palette.Rows, row => row.Label == "Check Git again"); // only when Git is missing
    }

    [Fact]
    public async Task Commands_run_from_the_palette_are_listed_first_newest_first_and_saved()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        foreach (var filter in new[] { "split", "unified", "split", "sidebar" })
        {
            Palette.IsOpen = true;
            Palette.Filter = filter;
            Palette.RunHighlightedCommand.Execute(null);
        }

        Palette.IsOpen = true;

        Assert.Equal("Recent", Assert.IsType<PaletteHeader>(Palette.Entries[0]).Title);
        Assert.Equal(["Toggle sidebar", "Split diff", "Unified diff"], Palette.Rows.Where(row => row.Item.Section == "Recent").Select(row => row.Label));
        Assert.Equal("Toggle sidebar", Highlighted.Label);
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > 0 && _ui.H.Git.SavedStates[^1].RecentCommands.Count == 3);
        Assert.Equal(["Toggle sidebar", "Split diff", "Unified diff"], _ui.H.Git.SavedStates[^1].RecentCommands);

        Palette.Filter = "split"; // typing hides the Recent section
        Assert.DoesNotContain(Palette.Rows, row => row.Item.Section == "Recent");
    }

    [Fact]
    public void Recents_keep_five_distinct_commands_and_drop_unknown_ones()
    {
        Palette.Recents.Apply(["Fetch", "Gone command", "Push", "Fetch", "Pull", "Refresh", "Stage all", "Unstage all"]);
        Palette.IsOpen = true;

        var recent = Palette.Rows.Where(row => row.Item.Section == "Recent").ToList();
        Assert.Equal(["Fetch", "Push", "Pull", "Refresh"], recent.Select(row => row.Label)); // 5 kept; "Gone command" no longer exists
        Assert.All(recent, row => Assert.False(row.IsEnabled)); // no repository: still listed, dimmed
    }

    [Fact]
    public async Task Typing_ranks_and_highlights_the_best_runnable_match()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        Palette.IsOpen = true;

        Palette.Filter = "stage";
        Assert.Equal(["Stage all", "Unstage all", "Stash changes…"], Palette.Rows.Select(row => row.Label)); // "STAsh chanGEs" matches loosely, so it ranks last
        Assert.Same(Row("Stage all"), Highlighted);
        Assert.Equal(0, Row("Stage all").Ranges[0].Start);

        Palette.Filter = "download"; // an alias: found, but nothing in the label is bold
        Assert.Equal("Fetch", Palette.Rows.Single().Label);
        Assert.Empty(Palette.Rows.Single().Ranges);
    }

    [Fact]
    public void Without_a_repository_commands_that_need_one_are_dimmed_with_the_reason_and_skipped_by_the_arrows()
    {
        Palette.IsOpen = true;
        Palette.Filter = "re";

        var refresh = Row("Refresh");
        Assert.False(refresh.IsEnabled);
        Assert.Equal("Open a repository first", refresh.Tooltip);
        Assert.False(refresh.IsHighlighted);
        Assert.True(Highlighted.IsEnabled);

        for (var i = 0; i < 10; i++)
        {
            Palette.Move(1);
            Assert.True(Highlighted.IsEnabled);
        }

        Palette.RunCommand.Execute(refresh); // a dimmed row does nothing, and the palette stays open
        Assert.True(Palette.IsOpen);
    }

    [Fact]
    public void Running_a_row_closes_the_palette_and_runs_the_same_command_as_its_button()
    {
        Palette.IsOpen = true;
        Palette.Filter = "sidebar";

        Palette.RunHighlightedCommand.Execute(null);

        Assert.False(Palette.IsOpen);
        Assert.False(_ui.Sidebar.IsVisible);
    }

    [Fact]
    public async Task Theme_rows_set_the_theme_and_commit_focuses_the_composer_in_changes()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        Palette.IsOpen = true;
        Palette.Filter = "dark";
        Palette.RunHighlightedCommand.Execute(null);
        Assert.Equal(ThemePreference.Dark, _ui.Theme.Preference);

        _ui.Workspace.ShowHistoryCommand.Execute(null);
        var focused = 0;
        _ui.Commit.FocusRequested += (_, _) => focused++;
        Palette.IsOpen = true;
        Palette.Filter = "commit…";
        Palette.RunHighlightedCommand.Execute(null);

        Assert.Equal(1, focused);
        Assert.True(_ui.Workspace.IsChanges);
    }

    [Fact]
    public void No_match_says_so()
    {
        Palette.IsOpen = true;
        Palette.Filter = "zzq";

        Assert.True(Palette.HasNoMatches);
        Assert.Empty(Palette.Entries);
        Assert.Equal("No commands, branches or files match 'zzq'", Palette.NoMatchesText);
    }

    [Fact]
    public async Task Rows_are_read_live_on_each_open()
    {
        Palette.IsOpen = true;
        Assert.False(Row("Refresh").IsEnabled);
        Palette.IsOpen = false;

        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        Palette.IsOpen = true;

        Assert.True(Row("Refresh").IsEnabled);
    }

    [Fact]
    public void The_palette_is_one_of_the_toolbar_pickers_only_one_of_which_is_open()
    {
        _ui.Picker.IsOpen = true;
        Palette.IsOpen = true;
        Assert.False(_ui.Picker.IsOpen);

        _ui.Branches.IsOpen = true;
        Assert.False(Palette.IsOpen);

        Palette.IsOpen = true;
        Assert.False(_ui.Branches.IsOpen);
        Assert.True(_ui.Toolbar.ClosePickers());
        Assert.False(Palette.IsOpen);
    }

    [Fact]
    public void Ctrl_k_opens_the_palette_except_while_a_dialog_is_open_and_esc_closes_it_before_the_toast()
    {
        var dialog = new DialogViewModel("Confirm", DialogTone.Danger);
        _ = _ui.Overlay.ShowAsync(dialog);
        _ui.Shell.Shortcuts.OpenPalette.Execute(null);
        Assert.False(Palette.IsOpen);

        dialog.Close(null);
        _ui.Shell.Shortcuts.OpenPalette.Execute(null);
        Assert.True(Palette.IsOpen);

        _ui.Shell.Shortcuts.Escape.Execute(null);
        Assert.False(Palette.IsOpen);
    }
}
