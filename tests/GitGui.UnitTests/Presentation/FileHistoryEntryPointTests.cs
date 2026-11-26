using GitGui.App.ViewModels;
using GitGui.Application.Compare;
using GitGui.Application.History;
using GitGui.Application.Stashes;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Every way into the File tab and the start each one sends, and the palette's Files section.</summary>
public sealed class FileHistoryEntryPointTests
{
    private readonly Ui _ui = new();

    private static readonly string Commit = FakeFileHistory.Id(5);
    private static readonly string Base = FakeFileHistory.Id(6);
    private static readonly string OtherHead = FakeFileHistory.Id(7);

    private static GitCommitFile File(string path) => new(path, null, GitFileState.Modified);

    [Fact]
    public async Task A_changed_file_starts_at_head_with_the_working_file_and_the_header_opens_it()
    {
        await _ui.H.OpenAAsync(Harness.Modified("src/a.cs"));
        _ui.H.FileHistory.Histories["src/a.cs"] = [FakeFileHistory.Revision(1, "add", "src/a.cs", GitFileState.Added)];
        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];
        var header = _ui.Diff.Header!;

        Assert.Equal(new FileHistoryRequest("src/a.cs", FileHistoryStart.Head, FileHistoryView.Diff), header.HistoryRequest);
        Assert.Equal(FileHistoryView.Blame, header.BlameRequest!.View);
        Assert.Equal(("File history of a.cs", "Blame a.cs"), (header.HistoryName, header.BlameName));

        _ui.Diff.FileEntry!.OpenCommand.Execute(header.BlameRequest);

        Assert.True(_ui.Workspace.IsFile);
        Assert.True(_ui.Blame.Options.IsBlame);
        Assert.Equal("src/a.cs", _ui.FileHistory.Request?.Path);
    }

    [Fact]
    public void A_file_in_a_commit_starts_at_that_commit()
    {
        var header = DiffHeaderViewModel.For(new CommitFileRequest(new HistoryScope(Guid.NewGuid(), "h"), Commit, File("x.cs")));

        Assert.Equal(FileHistoryStart.At(Commit), header.HistoryRequest?.Start);
    }

    [Fact]
    public void A_stash_file_starts_at_the_stash_base()
    {
        var stash = new GitStash(0, FakeFileHistory.Id(8), "WIP on main", [Base, FakeFileHistory.Id(9)], DateTimeOffset.Now);
        var header = DiffHeaderViewModel.For(new StashFileSelection(new StashScope(Guid.NewGuid(), 1), stash, new GitStashFile(File("x.cs"), stash.Id, false), "x"));

        Assert.Equal(FileHistoryStart.At(Base), header.HistoryRequest?.Start);
    }

    [Fact]
    public void The_file_tab_own_diff_has_no_history_buttons()
    {
        var row = FileRevisionRowViewModel.Uncommitted(File("x.cs"));

        Assert.False(DiffHeaderViewModel.For(new FileRevisionSelection(new HistoryScope(Guid.NewGuid(), "h"), row, "x")).HasFileHistory);
    }

    [Theory]
    [InlineData(CompareView.AB, true, null)]
    [InlineData(CompareView.AB, false, "b")]
    [InlineData(CompareView.ASinceBase, false, "a")]
    [InlineData(CompareView.BSinceBase, true, "b")]
    public void A_compare_file_starts_at_the_side_it_shows(CompareView view, bool aIsOpen, string? side)
    {
        var a = aIsOpen ? CompareSideSpec.Worktree(@"C:\repos\a") : CompareSideSpec.Branch("refs/heads/a");
        var request = new CompareRequest(Guid.NewGuid(), a, CompareSideSpec.Worktree(@"C:\repos\other"), true);
        var result = new CompareResult(
            request,
            new CompareSides(new CompareSide("ta", Commit), new CompareSide("tb", OtherHead), null),
            new CompareLists(CompareFileList.Empty, CompareFileList.Empty, CompareFileList.Empty, new HashSet<string>()),
            CompareConflicts.NotRun(CompareConflictCheck.NoBase));

        var start = CompareStarts.For(result, view, @"C:\REPOS\A");

        var expected = side switch { "a" => FileHistoryStart.At(Commit), "b" => FileHistoryStart.At(OtherHead), _ => FileHistoryStart.Head };
        Assert.Equal(expected, start);
    }

    [Fact]
    public async Task The_palette_lists_tracked_files_only_with_a_filter_capped_at_twenty()
    {
        await _ui.H.OpenAAsync();
        _ui.H.FileHistory.Tracked.AddRange(Enumerable.Range(1, 30).Select(n => $"src/Service{n}.cs").Append("README.md"));
        _ui.Palette.IsOpen = true;
        await Ui.UntilAsync(() => _ui.H.FileHistory.TrackedCalls > 0);
        await Task.Delay(50);

        Assert.DoesNotContain(_ui.Palette.Rows, row => row.Item.Section == PaletteFiles.Section);

        _ui.Palette.Filter = "service";
        Assert.Equal(PaletteFiles.FilteredLimit, _ui.Palette.Rows.Count(row => row.Item.Section == PaletteFiles.Section));

        _ui.Palette.Filter = "readme";
        var row = Assert.Single(_ui.Palette.Rows, row => row.Item.Section == PaletteFiles.Section);
        Assert.Equal("History: README.md", row.Label);
        row.Item.Command.Execute(row.Item.Parameter);
        Assert.True(_ui.Workspace.IsFile);
        Assert.Equal(new FileHistoryRequest("README.md", FileHistoryStart.Head), _ui.FileHistory.Request);
    }

    [Fact]
    public async Task Current_file_commands_are_dimmed_without_a_file_and_open_the_diffs_file()
    {
        await _ui.H.OpenAAsync(Harness.Modified("src/a.cs"));
        _ui.Changes.SelectedWorking = null;
        _ui.Palette.IsOpen = true;
        _ui.Palette.Filter = "current file";

        var history = _ui.Palette.Rows.Single(row => row.Label == "File history of current file");
        Assert.False(history.IsEnabled);
        Assert.Equal(PaletteFiles.NoFile, history.Tooltip);

        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];
        _ui.Palette.Filter = "blame current";
        var blame = _ui.Palette.Rows.Single(row => row.Label == "Blame current file");
        Assert.True(blame.IsEnabled);
        blame.Item.Command.Execute(blame.Item.Parameter);

        Assert.True(_ui.Workspace.IsFile);
        Assert.True(_ui.Blame.Options.IsBlame);
    }
}
