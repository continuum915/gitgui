using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The Changes pane's filter, folder tree, and staging what is shown.</summary>
public sealed class ChangeListTests
{
    private readonly Ui _ui = new();

    private ChangesViewModel Changes => _ui.Changes;

    private static GitFileStatus Untracked(string path) => Harness.File(path, GitFileState.Untracked, GitFileState.Untracked);

    // One line per row: folders as "name/ (count)", files by name, indented two spaces per level.
    private static string[] Outline(IEnumerable<object> rows) =>
        rows.Select(row => row switch
        {
            ChangeFolderViewModel folder => $"{new string(' ', folder.Depth * 2)}{folder.Name}/ ({folder.Count}){(folder.IsExpanded ? "" : " +")}",
            ChangeEntryViewModel entry => new string(' ', entry.Depth * 2) + entry.Name,
            _ => throw new InvalidOperationException()
        }).ToArray();

    private void AssertLastIndexCall(string operation, params string[] paths)
    {
        Assert.Equal(operation, _ui.H.Git.IndexCalls[^1].Operation);
        Assert.Equal(paths, _ui.H.Git.IndexCalls[^1].Paths);
    }

    private Task OpenAsync() => _ui.H.OpenAAsync(
        Harness.Modified("src/App/Views/Main.axaml"),
        Harness.Modified("src/App/Views/Main.axaml.cs"),
        Untracked("src/App/ViewModels/MainViewModel.cs"),
        Harness.Modified("README.md"),
        Harness.Modified("tests/Unit/AppTests.cs"),
        Harness.StagedModified("src/App/App.csproj"));

    [Theory]
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "views", true)]
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "VIEWS main", true)]
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "views other", false)] // every word must match
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "*.axaml", true)]
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "*.cs", false)]
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "*.cs *.AXAML", true)] // any pattern will do
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "src/*.axaml", false)] // * stays within a folder
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "src/**/*.axaml", true)]
    [InlineData("Main.axaml", GitFileState.Modified, "**/*.axaml", true)] // **/ also matches no folder
    [InlineData("src/App/Views/Main.axaml", GitFileState.Modified, "Ma?n.*", true)]
    [InlineData("src/a.cs", GitFileState.Untracked, "is:untracked", true)]
    [InlineData("src/a.cs", GitFileState.Modified, "is:untracked", false)]
    [InlineData("src/a.cs", GitFileState.Added, "is:new", true)]
    [InlineData("src/a.cs", GitFileState.Untracked, "IS:NEW", true)]
    [InlineData("src/a.cs", GitFileState.Deleted, "is:modified is:deleted", true)] // any status will do
    [InlineData("src/a.json", GitFileState.Modified, "-*.json", false)]
    [InlineData("src/a.cs", GitFileState.Untracked, "-is:untracked", false)]
    [InlineData("src/a.cs", GitFileState.Modified, "src -test", true)]
    [InlineData("src/test/a.cs", GitFileState.Modified, "src -test", false)]
    [InlineData("src/a.cs", GitFileState.Modified, "is:nonsense", false)] // an unknown status is plain text
    [InlineData("src/a-b.cs", GitFileState.Modified, "a-b", true)]
    [InlineData("src/a.cs", GitFileState.Modified, "   ", true)]
    public void The_filter_matches_words_patterns_statuses_and_exclusions(string path, GitFileState state, string filter, bool expected) =>
        Assert.Equal(expected, ChangeFilter.Parse(filter).Matches(path, state));

    [Fact]
    public async Task The_tree_lists_folders_first_and_joins_folders_that_only_hold_one_folder()
    {
        await OpenAsync();
        Changes.Options.IsTree = true;

        Assert.Equal(
        [
            "src/App/ (3)",
            "  ViewModels/ (1)",
            "    MainViewModel.cs",
            "  Views/ (2)",
            "    Main.axaml",
            "    Main.axaml.cs",
            "tests/Unit/ (1)",
            "  AppTests.cs",
            "README.md"
        ], Outline(Changes.WorkingList.Rows));
        Assert.Equal(["src/App/ (1)", "  App.csproj"], Outline(Changes.StagedList.Rows));
        Assert.True(Changes.Working.All(entry => entry.InTree && !entry.ShowsFolder));

        Changes.Options.IsTree = false;
        Assert.Equal(["Main.axaml", "Main.axaml.cs", "MainViewModel.cs", "README.md", "AppTests.cs"], Outline(Changes.WorkingList.Rows));
        Assert.True(Changes.Working.All(entry => entry.ShowsFolder && entry.Indent == 0));
    }

    [Fact]
    public async Task Filtering_narrows_both_sections_counts_what_is_shown_and_stage_all_takes_only_those()
    {
        await OpenAsync();

        Changes.Options.FilterText = "*.cs";

        Assert.Equal(["src/App/Views/Main.axaml.cs", "src/App/ViewModels/MainViewModel.cs", "tests/Unit/AppTests.cs"], Changes.WorkingList.Rows.Cast<ChangeEntryViewModel>().Select(entry => entry.Path));
        Assert.Equal(5, Changes.Working.Count); // the full list still drives counts elsewhere (commit label, sidebar)
        Assert.Equal("3 of 5", Changes.WorkingList.CountText);
        Assert.Equal("Stage the 3 shown files", Changes.WorkingList.AllTooltip);
        Assert.Equal("0 of 1", Changes.StagedList.CountText);
        Assert.True(Changes.StagedList.ShowsFilterNote);
        Assert.False(Changes.UnstageAllCommand.CanExecute(null));

        await Changes.StageAllCommand.ExecuteAsync(null);
        AssertLastIndexCall("stage", "src/App/Views/Main.axaml.cs", "src/App/ViewModels/MainViewModel.cs", "tests/Unit/AppTests.cs");

        await Changes.Options.ClearFilterCommand.ExecuteAsync(null);
        Assert.Equal("5", Changes.WorkingList.CountText);
        Assert.Equal("Stage all", Changes.WorkingList.AllTooltip);
    }

    [Fact]
    public async Task Status_terms_and_exclusions_combine_and_conflicts_are_never_filtered()
    {
        await _ui.H.OpenAAsync(
            Harness.File("src/Conflicted.cs", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true),
            Harness.Modified("src/Edited.cs"),
            Untracked("src/New.cs"),
            Untracked("notes.txt"));

        Changes.Options.FilterText = "src -is:untracked";

        Assert.Equal(["src/Edited.cs"], Changes.WorkingList.Shown.Select(entry => entry.Path));
        Assert.Equal(["src/Conflicted.cs"], Changes.Conflicts.Select(entry => entry.Path));
    }

    [Fact]
    public async Task A_folder_stages_or_unstages_the_shown_files_inside_it()
    {
        await OpenAsync();
        Changes.Options.IsTree = true;
        Changes.Options.FilterText = "-*.axaml";

        var src = Assert.IsType<ChangeFolderViewModel>(Changes.WorkingList.Rows[0]);
        Assert.Equal(("src/App", "Stage folder src/App"), (src.Path, src.ActionName));
        await Changes.Staging.StageFolder.ExecuteAsync(src);
        AssertLastIndexCall("stage", "src/App/ViewModels/MainViewModel.cs", "src/App/Views/Main.axaml.cs");

        var staged = Assert.IsType<ChangeFolderViewModel>(Changes.StagedList.Rows[0]);
        await Changes.Staging.UnstageFolder.ExecuteAsync(staged);
        AssertLastIndexCall("unstage", "src/App/App.csproj");
    }

    [Fact]
    public async Task A_closed_folder_hides_its_files_until_opened_and_stays_closed_across_a_refresh()
    {
        await OpenAsync();
        Changes.Options.IsTree = true;
        var views = Changes.WorkingList.Folder("src/App/Views")!;

        await Changes.Options.ToggleFolderCommand.ExecuteAsync(views);
        Assert.Equal(["src/App/ (3)", "  ViewModels/ (1)", "    MainViewModel.cs", "  Views/ (2) +", "tests/Unit/ (1)", "  AppTests.cs", "README.md"], Outline(Changes.WorkingList.Rows));
        Assert.Equal("Expand src/App/Views", Changes.WorkingList.Folder("src/App/Views")!.ToggleName);

        await _ui.H.Sessions.RefreshAsync();
        Assert.False(Changes.WorkingList.Folder("src/App/Views")!.IsExpanded);
        Assert.True(Changes.StagedList.Folder("src/App")!.IsExpanded); // the same path in Staged is its own folder

        await Changes.Options.ExpandCommand.ExecuteAsync(Changes.WorkingList.Folder("src/App/Views"));
        Assert.Equal(9, Changes.WorkingList.Rows.Count);
    }

    [Fact]
    public async Task Selecting_a_folder_keeps_the_diff_and_space_stages_the_folder()
    {
        await OpenAsync();
        Changes.Options.IsTree = true;
        var shown = new List<ComparisonSelection?>();
        Changes.ComparisonSelected += (_, comparison) => shown.Add(comparison);
        Changes.SelectedWorking = Changes.Working.Single(entry => entry.Name == "README.md");

        Changes.Selection.WorkingRow = Changes.WorkingList.Folder("tests/Unit");
        Assert.Null(Changes.SelectedWorking);
        Assert.True(Changes.Selection.IsFolderSelected);
        Assert.Single(shown); // only README.md's diff was shown

        Changes.Selection.StagedRow = null; // the other list clearing its selection leaves the folder alone
        Changes.Selection.WorkingRow = null; // and so does this list, which still shows the folder selected
        Assert.Equal("tests/Unit", Changes.Selection.Folder?.Path);

        await Changes.Staging.ActOnWorking.ExecuteAsync(null);
        AssertLastIndexCall("stage", "tests/Unit/AppTests.cs");

        await _ui.H.Sessions.RefreshAsync();
        Assert.Equal("tests/Unit", Changes.Selection.Folder?.Path);
        Assert.Same(Changes.Selection.Folder, Changes.Selection.WorkingRow);
    }

    [Fact]
    public async Task Filtering_out_the_selected_file_clears_the_diff_and_clearing_the_filter_does_not_bring_it_back()
    {
        await OpenAsync();
        var shown = new List<ComparisonSelection?>();
        Changes.ComparisonSelected += (_, comparison) => shown.Add(comparison);
        Changes.SelectedWorking = Changes.Working.Single(entry => entry.Name == "README.md");

        Changes.Options.FilterText = "readme";
        Assert.Equal("README.md", Changes.SelectedWorking?.Name); // still listed: the diff stays
        Assert.Single(shown);

        Changes.Options.FilterText = "*.cs";
        Assert.Null(Changes.SelectedWorking);
        Assert.Null(shown[^1]);

        Changes.Options.FilterText = string.Empty;
        Assert.Null(Changes.SelectedWorking);
    }
}
