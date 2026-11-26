using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The Branches, Changed files and Recent repositories sections.</summary>
public sealed class PaletteSourcesTests
{
    private readonly Ui _ui = new();

    private FakeGit Git => _ui.H.Git;

    private CommandPaletteViewModel Palette => _ui.Palette;

    private static GitBranch Local(string name, bool current = false, string? worktree = null) =>
        new(name, "refs/heads/" + name, "1234567890abcdef") { IsCurrent = current, WorktreePath = worktree };

    private IEnumerable<string> Section(string title) =>
        Palette.Rows.Where(row => row.Item.Section == title).Select(row => row.Label);

    private PaletteRow Row(string label) => Palette.Rows.Single(row => row.Label == label);

    private async Task StartAsync(params GitFileStatus[] files)
    {
        _ui.SidebarLists.IsActive = false; // the palette must load branches itself, without the sidebar
        Git.Branches.AddRange([Local("feature/limits"), Local("main", current: true), Local("fix/rounding", worktree: Harness.RepoB)]);
        Git.AddRepository(Harness.RepoA, Harness.Status(files));
        Git.AddRepository(Harness.RepoB, Harness.Status());
        Git.State = new AppState(Harness.RepoA, [Harness.RepoA, Harness.RepoB, @"C:\repos\ledger\"]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
    }

    private async Task OpenPaletteAsync()
    {
        Palette.IsOpen = true;
        await Ui.UntilAsync(() => Section("Branches").Any());
    }

    [Fact]
    public async Task Sections_follow_commands_in_order_and_branches_load_when_the_palette_opens()
    {
        await StartAsync(Harness.Modified("src/Ledger/Account.cs"));
        await OpenPaletteAsync();

        var headers = Palette.Entries.OfType<PaletteHeader>().Select(header => header.Title);
        Assert.Equal(["Commands", "Branches", "Changed files", "Recent repositories"], headers);
        Assert.Equal(["main", "feature/limits", "fix/rounding"], Section("Branches")); // current first
        Assert.Equal("✓", Row("main").Item.Marker);
        Assert.Equal("open b", Row("fix/rounding").Item.Detail);
    }

    [Fact]
    public async Task Choosing_a_branch_switches_like_the_picker_and_one_held_elsewhere_opens_its_worktree()
    {
        await StartAsync();
        await OpenPaletteAsync();
        Palette.Filter = "limits";
        Palette.RunHighlightedCommand.Execute(null);
        await Ui.UntilAsync(() => Git.SwitchCalls.Count == 1);
        Assert.Equal("feature/limits", Git.SwitchCalls[0]);

        await OpenPaletteAsync();
        Palette.Filter = "fix/r";
        Palette.RunHighlightedCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);
        Assert.Single(Git.SwitchCalls);
    }

    [Fact]
    public async Task Files_match_on_the_name_first_and_choosing_one_shows_it_in_changes()
    {
        await StartAsync(Harness.StagedModified("src/commit/Readme.md"), Harness.Modified("docs/Commit.cs"));
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        await OpenPaletteAsync();

        Palette.Filter = "commit";
        Assert.Equal(["docs/Commit.cs", "src/commit/Readme.md"], Section("Changed files"));
        Assert.Equal("M", Row("docs/Commit.cs").Item.Marker);
        Assert.Equal("staged", Row("src/commit/Readme.md").Item.Detail);

        Palette.RunCommand.Execute(Row("src/commit/Readme.md"));

        Assert.True(_ui.Workspace.IsChanges);
        Assert.Equal("src/commit/Readme.md", _ui.Changes.SelectedStaged?.Path);
    }

    [Fact]
    public async Task Recents_leave_out_the_open_repository_and_open_on_enter()
    {
        await StartAsync();
        await OpenPaletteAsync();

        Assert.Equal(["b", "ledger"], Section("Recent repositories"));
        Assert.Equal(Harness.RepoB, Row("b").Item.Detail);

        Palette.Filter = "repos\\b"; // the path is an alias
        Palette.RunCommand.Execute(Row("b"));
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);
    }

    [Fact]
    public async Task An_empty_filter_shows_a_few_rows_per_section_and_typing_shows_them_all()
    {
        var files = Enumerable.Range(1, 8).Select(i => Harness.Modified($"src/File{i}.cs")).ToArray();
        await StartAsync(files);
        await OpenPaletteAsync();

        Assert.Equal(PaletteSources.EmptyFilterLimit, Section("Changed files").Count());

        Palette.Filter = "file";
        Assert.Equal(8, Section("Changed files").Count());
    }

    [Fact]
    public async Task Without_a_repository_only_commands_and_recents_are_listed()
    {
        Git.State = new AppState(null, [Harness.RepoB]);
        Git.AddRepository(Harness.RepoB, Harness.Status());
        await _ui.Bar.StartCommand.ExecuteAsync(null);

        Palette.IsOpen = true;

        var headers = Palette.Entries.OfType<PaletteHeader>().Select(header => header.Title);
        Assert.Equal(["Commands", "Recent repositories"], headers);
    }
}
