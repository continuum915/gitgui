using GitGui.App.ViewModels;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Several rows selected with Shift or Ctrl in the Staged or Changes list (the list reports them; the primary row drives the diff).</summary>
public sealed class ChangeMultiSelectTests
{
    private readonly Ui _ui = new();

    private ChangesViewModel Changes => _ui.Changes;

    private ChangeSelectionViewModel Selection => Changes.Selection;

    private ChangeEntryViewModel Working(string path) => Changes.WorkingList.Files.Single(entry => entry.Path == path);

    private ChangeFolderViewModel Folder(string path) => Changes.WorkingList.Folder(path)!;

    private Task OpenAsync() => _ui.H.OpenAAsync(
        Harness.Modified("src/a.cs"),
        Harness.Modified("src/b.cs"),
        Harness.Modified("docs/c.md"),
        Harness.StagedModified("s.txt"));

    // What the list does on a Shift or Ctrl click: the first row is the one its SelectedItem binding writes.
    private void Click(params object[] rows)
    {
        Selection.WorkingRow = rows[0];
        Selection.Report(ChangeSection.Working, rows);
    }

    [Fact]
    public async Task The_selected_rows_give_their_files_once_each_and_only_for_their_own_list()
    {
        await OpenAsync();
        await Changes.Options.ToggleTreeCommand.ExecuteAsync(null);

        Click(Working("docs/c.md"), Folder("src"), Working("src/a.cs"));

        Assert.True(Selection.IsMultiple);
        Assert.Equal(["docs/c.md", "src/a.cs", "src/b.cs"], Selection.Paths(ChangeSection.Working).Order());
        Assert.Empty(Selection.Paths(ChangeSection.Staged));
        Assert.Equal("docs/c.md", Selection.Working?.Path); // the diff stays on the primary row
    }

    [Fact]
    public async Task One_row_is_not_a_multiple_selection_and_an_empty_report_changes_nothing()
    {
        await OpenAsync();
        Selection.Working = Working("src/a.cs");
        Assert.False(Selection.IsMultiple);
        Assert.Equal(["src/a.cs"], Selection.Paths(ChangeSection.Working));

        Click(Working("src/a.cs"), Working("src/b.cs"));
        Selection.Report(ChangeSection.Working, []); // a list clearing itself
        Assert.Equal(["src/a.cs", "src/b.cs"], Selection.Paths(ChangeSection.Working));
    }

    [Fact]
    public async Task Selecting_in_the_staged_list_drops_the_rows_selected_in_changes()
    {
        await OpenAsync();
        Click(Working("src/a.cs"), Working("src/b.cs"));

        Selection.Staged = Changes.Staged.Single();

        Assert.Empty(Selection.Rows(ChangeSection.Working));
        Assert.Equal(["s.txt"], Selection.Paths(ChangeSection.Staged));
        Assert.False(Selection.IsMultiple);
    }

    [Fact]
    public async Task Rows_still_shown_after_a_filter_or_the_tree_switch_stay_selected()
    {
        await OpenAsync();
        Click(Working("src/a.cs"), Working("src/b.cs"), Working("docs/c.md"));

        Changes.Options.FilterText = "*.cs";
        Assert.Equal(["src/a.cs", "src/b.cs"], Selection.Paths(ChangeSection.Working));
        Assert.All(Selection.Rows(ChangeSection.Working), row => Assert.Contains(row, Changes.WorkingList.Rows)); // the new rows, not the old ones

        await Changes.Options.ToggleTreeCommand.ExecuteAsync(null);
        Assert.Equal(["src/a.cs", "src/b.cs"], Selection.Paths(ChangeSection.Working));
        Assert.Equal("src/a.cs", Selection.Working?.Path);
    }

    [Fact]
    public async Task When_a_filter_hides_the_primary_row_the_first_selected_row_still_shown_takes_its_place()
    {
        await OpenAsync();
        Click(Working("src/a.cs"), Working("docs/c.md"), Working("src/b.cs"));
        ComparisonSelection? shown = null;
        Changes.ComparisonSelected += (_, comparison) => shown = comparison;

        Changes.Options.FilterText = "-a.cs";

        Assert.Equal("src/b.cs", Selection.Working?.Path); // the first in list order
        Assert.Equal(["docs/c.md", "src/b.cs"], Selection.Paths(ChangeSection.Working).Order());
        Assert.Equal("src/b.cs", shown?.Request.Path);
    }

    [Fact]
    public async Task Closing_a_folder_drops_the_files_inside_it_but_keeps_the_folder()
    {
        await OpenAsync();
        await Changes.Options.ToggleTreeCommand.ExecuteAsync(null);
        Click(Folder("src"), Working("src/a.cs"), Working("docs/c.md"));

        await Changes.Options.ToggleFolderCommand.ExecuteAsync(Folder("src"));

        Assert.Equal("src", Selection.Folder?.Path);
        Assert.Equal([Working("docs/c.md"), Folder("src")], Selection.Rows(ChangeSection.Working)); // in list order
        Assert.Equal(["docs/c.md", "src/a.cs", "src/b.cs"], Selection.Paths(ChangeSection.Working).Order());
    }

    [Fact]
    public async Task Once_the_selected_files_are_staged_the_selection_follows_the_primary_file_alone()
    {
        await OpenAsync();
        Click(Working("src/a.cs"), Working("src/b.cs"));

        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(
            Harness.StagedModified("src/a.cs"), Harness.StagedModified("src/b.cs"), Harness.Modified("docs/c.md"), Harness.StagedModified("s.txt"));
        await _ui.H.Sessions.RefreshAsync();

        Assert.Equal("src/a.cs", Selection.Staged?.Path);
        Assert.Equal(["src/a.cs"], Selection.Paths(ChangeSection.Staged));
        Assert.Empty(Selection.Paths(ChangeSection.Working));
        Assert.False(Selection.IsMultiple);
    }

    [Fact]
    public async Task Space_stages_every_selected_file_and_a_folder_brings_the_files_shown_inside_it()
    {
        await OpenAsync();
        await Changes.Options.ToggleTreeCommand.ExecuteAsync(null);
        Click(Folder("src"), Working("docs/c.md"));

        await Changes.Staging.ActOnWorking.ExecuteAsync(null);

        Assert.Equal("stage", _ui.H.Git.IndexCalls[^1].Operation);
        Assert.Equal(["docs/c.md", "src/a.cs", "src/b.cs"], _ui.H.Git.IndexCalls[^1].Paths.Order());
    }

    [Fact]
    public async Task A_row_button_takes_the_selection_when_its_row_is_in_it_and_only_itself_otherwise()
    {
        await OpenAsync();
        Click(Working("src/a.cs"), Working("src/b.cs"));

        await Changes.Staging.StageRow.ExecuteAsync(Working("src/b.cs"));
        Assert.Equal(["src/a.cs", "src/b.cs"], _ui.H.Git.IndexCalls[^1].Paths.Order());

        await Changes.Staging.StageRow.ExecuteAsync(Working("docs/c.md"));
        Assert.Equal(["docs/c.md"], _ui.H.Git.IndexCalls[^1].Paths);

        await Changes.Staging.Stage.ExecuteAsync(Working("src/a.cs")); // the diff header's button: that file alone
        Assert.Equal(["src/a.cs"], _ui.H.Git.IndexCalls[^1].Paths);
    }

    [Fact]
    public async Task The_menu_says_how_many_files_it_acts_on_and_file_history_needs_one_file()
    {
        await OpenAsync();
        Selection.Working = Working("src/a.cs");
        Assert.Equal("Stage", Selection.StageLabel);
        Assert.True(Selection.IsOneFile);

        Click(Working("src/a.cs"), Working("src/b.cs"), Working("docs/c.md"));
        Assert.Equal("Stage 3 files", Selection.StageLabel);
        Assert.Equal("Unstage", Selection.UnstageLabel);
        Assert.False(Selection.IsOneFile);

        await Changes.Options.ToggleTreeCommand.ExecuteAsync(null);
        Click(Folder("src"));
        Assert.Equal("Stage 2 files", Selection.StageLabel); // files, not rows
        Assert.False(Selection.IsOneFile);
    }

    [Fact]
    public async Task A_refresh_that_changes_nothing_keeps_every_selected_row()
    {
        await OpenAsync();
        Click(Working("src/a.cs"), Working("docs/c.md"));

        await _ui.H.Sessions.RefreshAsync();

        Assert.Equal(["src/a.cs", "docs/c.md"], Selection.Paths(ChangeSection.Working));
        Assert.True(Selection.IsMultiple);
    }
}
