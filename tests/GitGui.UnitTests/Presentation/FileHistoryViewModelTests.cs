using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The File tab (open, replace, close, Ctrl+4), its rows, reads, Load more, Cancel and the main pane's diff.</summary>
public sealed class FileHistoryViewModelTests
{
    private const string Path = "src/Game/GameState.cs";
    private readonly Ui _ui = new();

    private FileHistoryViewModel File => _ui.FileHistory;

    private FakeFileHistory Fake => _ui.H.FileHistory;

    private static GitRepositoryStatus WithHead(string headId, params GitFileStatus[] files)
    {
        var status = Harness.Status(files);
        return status with { Branch = status.Branch with { HeadId = headId } };
    }

    private async Task OpenRepositoryAsync()
    {
        Fake.Histories[Path] =
        [
            FakeFileHistory.Revision(4, "Merge feature/score", Path, parents: 2),
            FakeFileHistory.Revision(3, "Move game state into Game", Path, GitFileState.Renamed, "src/GameState.cs"),
            FakeFileHistory.Revision(2, "Track the score", "src/GameState.cs"),
            FakeFileHistory.Revision(1, "Add game state", "src/GameState.cs", GitFileState.Added)
        ];
        Fake.Histories["README.md"] = [FakeFileHistory.Revision(5, "Readme", "README.md", GitFileState.Added)];
        Fake.Uncommitted[Path] = new GitCommitFile(Path, null, GitFileState.Modified) { Added = 3, Deleted = 1 };
        _ui.H.Git.AddRepository(Harness.RepoA, WithHead("head1", Harness.Modified(Path)));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    private async Task OpenFileAsync(string path = Path, FileHistoryStart? start = null)
    {
        _ui.Workspace.File.OpenCommand.Execute(new FileHistoryRequest(path, start ?? FileHistoryStart.Head));
        await Ui.UntilAsync(() => !File.Reader.IsLoading && File.Header.Count.Length > 0);
    }

    [Fact]
    public async Task Opening_a_file_shows_the_tab_with_the_uncommitted_row_on_top_and_its_diff()
    {
        await OpenRepositoryAsync();

        await OpenFileAsync();

        Assert.True(_ui.Workspace.IsFile);
        Assert.Equal("File · GameState.cs", File.Header.Tab);
        Assert.Equal(("src/Game/", "GameState.cs", "on main", "4 commits"), (File.Header.Folder, File.Header.Name, File.Header.Start, File.Header.Count));
        Assert.Equal([FileHistoryText.UncommittedRow, "Merge feature/score", "Move game state into Game", "Track the score", "Add game state"], File.Rows.Select(r => r.Subject));
        var top = File.Rows[0];
        Assert.True(top.IsUncommitted);
        Assert.Equal(("M", "+3 −1"), (top.Badge, top.Counts));
        Assert.Same(top, File.SelectedRow);
        Assert.IsType<FileHistoryContent>(_ui.Workspace.MainContent);
        await Ui.UntilAsync(() => _ui.H.Git.DiffCalls.Count > 0);
        Assert.Equal(GitDiffSide.Uncommitted, _ui.H.Git.DiffCalls[^1].Target.Side);
        Assert.Equal("UNCOMMITTED", _ui.Diff.Header?.Side);
    }

    [Fact]
    public async Task Rows_show_merges_renames_and_the_old_path_below_a_rename()
    {
        await OpenRepositoryAsync();

        await OpenFileAsync();

        Assert.True(File.Rows[1].IsMerge);
        Assert.Equal("renamed from src/GameState.cs", File.Rows[2].RenamedFrom);
        Assert.Equal(("R", null), (File.Rows[2].Badge, File.Rows[2].OldPath));
        Assert.Equal("src/GameState.cs", File.Rows[3].OldPath);
        Assert.Equal("  ·  src/GameState.cs", File.Rows[3].PathNote);
        Assert.Equal("A", File.Rows[4].Badge);
        Assert.Equal(FakeFileHistory.Id(3)[..7], File.Rows[2].Hash);
    }

    [Fact]
    public async Task Choosing_a_commit_row_shows_its_diff_against_the_first_parent()
    {
        await OpenRepositoryAsync();
        await OpenFileAsync();

        File.SelectedRow = File.Rows[2];

        await Ui.UntilAsync(() => _ui.Diff.Header?.Side == FakeFileHistory.Id(3)[..7]);
        Assert.Equal("src/Game/", _ui.Diff.Header!.Folder);
        Assert.Equal("src/GameState.cs → ", _ui.Diff.Header.RenamedFrom);
    }

    [Fact]
    public async Task A_fixed_start_has_no_uncommitted_row_and_reads_once()
    {
        await OpenRepositoryAsync();

        await OpenFileAsync(start: FileHistoryStart.At(FakeFileHistory.Id(2)));
        _ui.H.Git.Statuses[Harness.RepoA] = WithHead("head2");
        await _ui.Bar.RefreshCommand.ExecuteAsync(null);

        Assert.Equal($"up to {FakeFileHistory.Id(2)[..7]}", File.Header.Start);
        Assert.Equal(["Track the score", "Add game state"], File.Rows.Select(r => r.Subject));
        Assert.Single(Fake.LogCalls);
    }

    [Fact]
    public async Task A_list_from_head_reads_again_when_head_moves_and_keeps_the_selected_commit()
    {
        await OpenRepositoryAsync();
        await OpenFileAsync();
        File.SelectedRow = File.Rows[3];

        Fake.Histories[Path].Insert(0, FakeFileHistory.Revision(9, "Newer", Path));
        _ui.H.Git.Statuses[Harness.RepoA] = WithHead("head2", Harness.Modified(Path));
        await _ui.Bar.RefreshCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => File.Rows.Any(r => r.Subject == "Newer"));

        Assert.Equal("Track the score", File.SelectedRow?.Subject);
        Assert.Equal("5 commits", File.Header.Count);
    }

    [Fact]
    public async Task Opening_another_file_replaces_the_first()
    {
        await OpenRepositoryAsync();
        await OpenFileAsync();

        await OpenFileAsync("README.md");

        Assert.Equal("File · README.md", File.Header.Tab);
        Assert.Equal(["Readme"], File.Rows.Select(r => r.Subject));
        Assert.True(_ui.Workspace.IsFile);
    }

    [Fact]
    public async Task Closing_returns_to_the_tab_shown_before_it_and_ctrl_4_needs_an_open_file()
    {
        await OpenRepositoryAsync();
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        Assert.False(_ui.Workspace.File.ShowCommand.CanExecute(null));
        await OpenFileAsync();
        _ui.Workspace.ShowCompareCommand.Execute(null);
        _ui.Workspace.File.ShowCommand.Execute(null);
        Assert.True(_ui.Workspace.IsFile);

        _ui.Workspace.File.CloseCommand.Execute(null);

        Assert.True(_ui.Workspace.IsCompare);
        Assert.False(File.IsOpen);
        Assert.False(_ui.Workspace.File.ShowCommand.CanExecute(null));
        Assert.Empty(File.Rows);
    }

    [Fact]
    public async Task Load_more_reads_again_with_twice_the_count()
    {
        await OpenRepositoryAsync();
        Fake.Histories[Path].AddRange(Enumerable.Range(10, FileHistoryReader.FirstTake).Select(n => FakeFileHistory.Revision(n, $"old {n}", Path)));
        await OpenFileAsync();
        Assert.True(File.HasMore);
        Assert.Equal("Newest 1,000 commits", File.Header.Count);

        File.Reader.LoadMoreCommand.Execute(null);
        await Ui.UntilAsync(() => !File.HasMore);

        Assert.Equal([1000, 2000], Fake.LogCalls.Select(call => call.Take));
        Assert.Equal(1004, File.Rows.Count(r => !r.IsUncommitted));
    }

    [Fact]
    public async Task Cancel_stops_a_read_and_the_list_keeps_what_it_had()
    {
        await OpenRepositoryAsync();
        Fake.LogHook = token => Task.Delay(Timeout.Infinite, token);
        _ui.Workspace.File.OpenCommand.Execute(new FileHistoryRequest(Path, FileHistoryStart.Head));
        Assert.True(File.Reader.IsLoading);

        File.Reader.CancelCommand.Execute(null);

        Assert.False(File.Reader.IsLoading);
        Assert.Empty(File.Rows);
        Assert.Null(File.Message);
    }

    [Fact]
    public async Task Empty_and_failed_histories_say_so()
    {
        await OpenRepositoryAsync();
        Fake.Uncommitted.Clear();

        await OpenFileAsync("new.txt");
        Assert.Equal(FileHistoryText.NoCommits, File.Message);
        Assert.Same(MainPaneMessage.SelectRevision, _ui.Workspace.MainContent);

        Fake.Failure = new InvalidOperationException("boom");
        _ui.Workspace.File.OpenCommand.Execute(new FileHistoryRequest(Path, FileHistoryStart.Head));
        await Ui.UntilAsync(() => File.Message is not null && !File.Reader.IsLoading);
        Assert.Equal("Could not read the history: boom", File.Message);
    }

    [Fact]
    public async Task Opening_another_repository_closes_the_tab()
    {
        await OpenRepositoryAsync();
        await OpenFileAsync();

        _ui.H.Git.AddRepository(Harness.RepoB, WithHead("b1"));
        await _ui.H.Sessions.OpenAsync(Harness.RepoB);
        await Ui.UntilAsync(() => !File.IsOpen);

        Assert.True(_ui.Workspace.IsChanges);
    }

    [Fact]
    public void The_file_tab_has_its_own_middle_width_within_its_limits()
    {
        var panes = _ui.Workspace.Panes;

        Assert.Equal((360d, PaneLayoutViewModel.FileLimits), panes.Middle(WorkspaceMode.File));
        Assert.Equal(560, panes.Remember(null, 1000, WorkspaceMode.File).File);
        Assert.Equal(520, panes.Middle(WorkspaceMode.History).Width);
    }
}
