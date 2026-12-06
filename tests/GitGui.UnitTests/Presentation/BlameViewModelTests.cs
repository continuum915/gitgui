using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The Blame view (toggle, cache, trail, limits, run actions) and Open in History.</summary>
public sealed class BlameViewModelTests
{
    private const string Path = "src/Game.cs";
    private readonly Ui _ui = new();

    private FileHistoryViewModel File => _ui.FileHistory;

    private BlameViewModel Blame => _ui.Blame;

    private FakeFileHistory Fake => _ui.H.FileHistory;

    private static readonly string Newest = FakeFileHistory.Id(3);
    private static readonly string Middle = FakeFileHistory.Id(2);
    private static readonly string Oldest = FakeFileHistory.Id(1);
    private static readonly string Outside = FakeFileHistory.Id(77);

    private static BlameCommit Commit(string id, string summary, int daysAgo, string? previous = null) =>
        new(id, "Mara Okafor", DateTimeOffset.Now.AddDays(-daysAgo), summary, Path)
        {
            PreviousId = previous,
            PreviousPath = previous is null ? null : Path,
            IsBoundary = previous is null
        };

    private async Task OpenAsync()
    {
        Fake.Histories[Path] = [FakeFileHistory.Revision(3, "newest", Path), FakeFileHistory.Revision(2, "middle", Path), FakeFileHistory.Revision(1, "add", Path, GitFileState.Added)];
        Fake.Uncommitted[Path] = new GitCommitFile(Path, null, GitFileState.Modified) { Added = 1, Deleted = 0 };
        var commits = new[] { Commit(Newest, "newest", 1, Middle), Commit(Middle, "middle", 5, Oldest), Commit(Oldest, "add", 9), Commit(Outside, "missed by follow", 3, Oldest) };
        Fake.Blames[(Newest, Path)] = FakeFileHistory.Blame(commits, (Oldest, "class Game"), (Oldest, "{"), (Middle, "    int score;"), (Newest, "    int lives;"), (Outside, "    int level;"), (Oldest, "}"));
        Fake.Blames[(Middle, Path)] = FakeFileHistory.Blame(commits, (Oldest, "class Game"), (Oldest, "{"), (Middle, "    int score;"), (Oldest, "}"));
        Fake.Blames[(null, Path)] = FakeFileHistory.Blame([.. commits, Commit(BlameCommit.UncommittedId, "Version of src/Game.cs", 0, Newest)], (Oldest, "class Game"), (BlameCommit.UncommittedId, "// todo"));
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(Harness.Modified(Path)));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.Workspace.File.OpenCommand.Execute(new FileHistoryRequest(Path, FileHistoryStart.Head, FileHistoryView.Blame));
        await Ui.UntilAsync(() => File.Rows.Count > 0 && !Blame.IsLoading && Blame.Rows.Count > 0);
    }

    private async Task SelectAsync(int row)
    {
        File.SelectedRow = File.Rows[row];
        await Ui.UntilAsync(() => !Blame.IsLoading && (Blame.Rows.Count > 0 || Blame.Message is not null));
    }

    [Fact]
    public async Task Blame_of_the_uncommitted_row_is_the_working_file_with_its_read_time()
    {
        await OpenAsync();

        Assert.Equal((null, Path, false), Fake.BlameCalls[^1]);
        Assert.Equal("the working file", Blame.Revision);
        Assert.StartsWith("Read at ", Blame.ReadAt, StringComparison.Ordinal);
        Assert.True(Blame.Rows[1].IsUncommitted);
        Assert.Equal(BlameText.NotCommitted, Blame.Rows[1].Hash);
    }

    [Fact]
    public async Task A_commit_row_shows_runs_with_their_first_line_and_the_newest_commit_brightest()
    {
        await OpenAsync();

        await SelectAsync(1);

        Assert.Equal(Newest[..7], Blame.Revision);
        Assert.Equal(string.Empty, Blame.ReadAt);
        Assert.Equal([true, false, true, true, true, true], Blame.Rows.Select(r => r.IsRunStart));
        Assert.Equal(1, Blame.Rows[3].Freshness);
        Assert.Equal(0, Blame.Rows[0].Freshness);
        Assert.Equal("    int score;", Blame.Rows[2].Text);
        Assert.NotEmpty(Blame.Rows[0].Spans);
    }

    [Fact]
    public async Task Commit_blames_are_cached_and_ignore_whitespace_reads_again()
    {
        await OpenAsync();
        await SelectAsync(1);
        await SelectAsync(2);
        var calls = Fake.BlameCalls.Count;

        await SelectAsync(1);
        Assert.Equal(calls, Fake.BlameCalls.Count);

        await Blame.Options.ToggleWhitespaceCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => Fake.BlameCalls.Count > calls && !Blame.IsLoading);
        Assert.Equal((Newest, Path, true), Fake.BlameCalls[^1]);
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > 0 && _ui.H.Git.SavedStates[^1].Settings!.IgnoreWhitespace);
        Assert.True(_ui.Diff.Whitespace.IgnoreWhitespace); // one option, shared with every diff
    }

    [Fact]
    public async Task Blame_the_parent_follows_previous_keeps_a_trail_and_goes_back()
    {
        await OpenAsync();
        await SelectAsync(1);
        var run = Blame.Rows[3];

        run.Actions!.BlameParentCommand.Execute(run);
        await Ui.UntilAsync(() => Blame.Revision == Middle[..7] && !Blame.IsLoading);

        Assert.Equal($"{Newest[..7]} › {Newest[..7]}^", Blame.Breadcrumb);
        Assert.True(Blame.CanGoBack);
        Assert.Same(Blame.Rows[3], Blame.ScrollTarget);
        Assert.False(Blame.Rows[0].Actions!.BlameParentCommand.CanExecute(Blame.Rows[0]));
        Assert.Equal(BlameText.AddedHere, Blame.Rows[0].ParentTooltip);

        Blame.BackCommand.Execute(null);
        await Ui.UntilAsync(() => Blame.Revision == Newest[..7] && !Blame.IsLoading);
        Assert.False(Blame.CanGoBack);
    }

    [Fact]
    public async Task Clicking_a_hash_selects_its_row_and_a_commit_the_list_lacks_is_shown_anyway()
    {
        await OpenAsync();
        await SelectAsync(1);

        var middle = Blame.Rows[2];
        middle.Actions!.ShowCommitCommand.Execute(middle);
        await Ui.UntilAsync(() => !Blame.IsLoading && Blame.Revision == Middle[..7]);
        Assert.Equal("middle", File.SelectedRow?.Subject);

        await SelectAsync(1);
        var outside = Blame.Rows[4];
        outside.Actions!.ShowCommitCommand.Execute(outside);
        await Ui.UntilAsync(() => Fake.BlameCalls.Any(call => call.Revision == Outside));

        Assert.Equal("newest", File.SelectedRow?.Subject);
        Assert.Equal("missed by follow", File.Shown?.Subject);
    }

    [Fact]
    public async Task Show_commit_changes_switches_to_the_diff_and_the_view_is_kept_from_row_to_row()
    {
        await OpenAsync();
        await SelectAsync(1);

        var run = Blame.Rows[2];
        run.Actions!.ShowChangesCommand.Execute(run);
        await Ui.UntilAsync(() => Blame.Options.IsDiff);
        Assert.Equal("middle", File.SelectedRow?.Subject);

        File.SelectedRow = File.Rows[3];
        await Ui.UntilAsync(() => !Blame.IsLoading);
        Assert.True(Blame.Options.IsDiff);
        Assert.Empty(Blame.Rows);
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > 0 && _ui.H.Git.SavedStates[^1].FileHistory?.View == FileHistoryView.Diff);
    }

    [Theory]
    [InlineData(BlameFileKind.Binary, "Blame isn't shown for binary files.")]
    [InlineData(BlameFileKind.Missing, "src/Game.cs isn't in ")]
    [InlineData(BlameFileKind.TooLarge, "This file is too large to blame here (25,000 lines).")]
    public async Task Limits_are_shown_in_the_pane(BlameFileKind kind, string message)
    {
        await OpenAsync();
        Fake.Blames[(Middle, Path)] = kind switch
        {
            BlameFileKind.Binary => BlameFile.Binary,
            BlameFileKind.Missing => BlameFile.Missing,
            _ => BlameFile.TooLarge(25_000)
        };
        var before = _ui.State.Message;

        await SelectAsync(2);

        Assert.StartsWith(message, Blame.Message, StringComparison.Ordinal);
        Assert.Empty(Blame.Rows);
        Assert.Equal(before, _ui.State.Message);
    }

    [Fact]
    public async Task A_git_refusal_says_git_could_not_blame_with_details()
    {
        await OpenAsync();
        Fake.BlameFailure = new GitCommandException("Git could not blame this file.", new GitCommandResult(128, string.Empty, "fatal: could not open object name list: missing"));

        await SelectAsync(2);

        Assert.Equal(BlameText.Refused, Blame.Message);
        Assert.Contains("could not open object name list", Blame.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Alt_b_toggles_only_in_the_file_tab()
    {
        await OpenAsync();
        var shortcuts = _ui.Shell.Shortcuts;

        shortcuts.ToggleBlame.Execute(null);
        await Ui.UntilAsync(() => Blame.Options.IsDiff);
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        shortcuts.ToggleBlame.Execute(null);

        Assert.True(Blame.Options.IsDiff);
    }

    [Fact]
    public async Task Open_in_history_pages_until_the_commit_and_otherwise_warns_and_stays()
    {
        await OpenAsync();
        _ui.H.Git.Log.AddRange(Enumerable.Range(0, 450).Select(n => new GitCommitSummary(n == 420 ? Middle : FakeFileHistory.Id(1000 + n), $"c{n}", "A", DateTimeOffset.Now, [])));

        File.RequestReveal(Middle);
        await Ui.UntilAsync(() => _ui.History.SelectedCommit?.Summary.Id == Middle);
        Assert.True(_ui.Workspace.IsHistory);

        _ui.Workspace.File.ShowCommand.Execute(null);
        File.RequestReveal(Outside);
        await Ui.UntilAsync(() => _ui.Workspace.IsFile && _ui.State.Message?.Contains("not on any branch", StringComparison.Ordinal) == true);
        Assert.Equal($"{Outside[..7]} is not on any branch, remote branch or tag.", _ui.State.Message);
    }

    [Fact]
    public void The_cache_keeps_the_last_twenty_and_the_trail_its_steps()
    {
        var cache = new BlameCache();
        for (var i = 0; i < 25; i++)
        {
            cache.Add($"c{i}", Path, false, BlameFile.Binary);
        }

        Assert.Equal(BlameCache.Size, cache.Count);
        Assert.Null(cache.Find("c0", Path, false));
        Assert.NotNull(cache.Find("c24", Path, false));
        Assert.Null(cache.Find("c24", Path, true));

        var trail = new BlameTrail();
        trail.Reset(new BlameTarget(null, Path, "Working file"));
        Assert.Equal(string.Empty, trail.Breadcrumb);
        trail.Push(new BlameTarget("abc", Path, "def1234^"));
        Assert.Equal("Working file › def1234^", trail.Breadcrumb);
        Assert.Equal("Working file", trail.Back()?.Label);
        Assert.Null(trail.Back()?.CommitId);
    }
}
