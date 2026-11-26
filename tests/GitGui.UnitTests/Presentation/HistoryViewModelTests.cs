using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class HistoryViewModelTests
{
    private readonly Ui _ui = new();

    private static GitCommitSummary Commit(int n) =>
        new($"{n:x8}aaaaaaaa", $"commit {n}", "Ann", new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero), n == 1 ? [] : [$"{n - 1:x8}aaaaaaaa"]);

    private static GitRepositoryStatus WithHead(string headId, params GitFileStatus[] files)
    {
        var status = Harness.Status(files);
        return status with { Branch = status.Branch with { HeadId = headId } };
    }

    private async Task OpenAsync(int commits = 3, params GitFileStatus[] files)
    {
        for (var n = commits; n >= 1; n--)
        {
            _ui.H.Git.Log.Add(Commit(n));
        }

        _ui.H.Git.AddRepository(Harness.RepoA, WithHead("head1", files));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    private void AddDetails(int n, params GitCommitFile[] files) =>
        _ui.H.Git.Details[Commit(n).Id] = new GitCommitDetails(Commit(n), $"message {n}", files);

    [Fact]
    public async Task Nothing_is_read_until_history_is_shown()
    {
        await OpenAsync();

        Assert.Empty(_ui.H.Git.LogCalls);
        Assert.Empty(_ui.History.Commits);
    }

    [Fact]
    public async Task Showing_history_loads_the_first_page_newest_first()
    {
        await OpenAsync(3);

        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 3);

        Assert.Equal(["commit 3", "commit 2", "commit 1"], _ui.History.Commits.Select(c => c.Subject));
        Assert.False(_ui.History.HasMore);
        Assert.Null(_ui.History.Message);
    }

    [Fact]
    public async Task A_full_page_offers_load_more_and_appending_keeps_the_selection()
    {
        await OpenAsync(HistoryViewModel.PageSize + 5);
        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Commits.Count == HistoryViewModel.PageSize);
        Assert.True(_ui.History.HasMore);
        AddDetails(HistoryViewModel.PageSize + 5);
        _ui.History.SelectedCommit = _ui.History.Commits[0];

        await _ui.History.LoadMoreCommand.ExecuteAsync(null);

        Assert.Equal(HistoryViewModel.PageSize + 5, _ui.History.Commits.Count);
        Assert.False(_ui.History.HasMore);
        Assert.Same(_ui.History.Commits[0], _ui.History.SelectedCommit);
        Assert.Equal(HistoryViewModel.PageSize, _ui.H.Git.LogCalls[1].Skip);
    }

    [Fact]
    public async Task Each_row_gets_its_graph_and_a_new_page_continues_the_lanes_without_changing_earlier_rows()
    {
        await OpenAsync(HistoryViewModel.PageSize + 5);
        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Commits.Count == HistoryViewModel.PageSize);
        var lastOfFirstPage = _ui.History.Commits[^1].Graph!;
        Assert.All(_ui.History.Commits, row => Assert.Equal(0, row.Graph!.Column));
        Assert.NotEmpty(lastOfFirstPage.Bottom); // its parent is on the next page: the line runs on

        await _ui.History.LoadMoreCommand.ExecuteAsync(null);

        Assert.Same(lastOfFirstPage, _ui.History.Commits[HistoryViewModel.PageSize - 1].Graph);
        var firstOfNextPage = _ui.History.Commits[HistoryViewModel.PageSize].Graph!;
        Assert.Equal(0, firstOfNextPage.Column);
        Assert.Contains(firstOfNextPage.Top, edge => edge.From == 0);
        Assert.Empty(_ui.History.Commits[^1].Graph!.Bottom); // the root closes the lane
    }

    [Fact]
    public async Task An_empty_repository_says_so()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);

        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Message is not null);

        Assert.Equal("No commits yet.", _ui.History.Message);
    }

    [Fact]
    public async Task Selecting_a_commit_shows_its_message_and_files_and_selecting_a_file_shows_its_diff()
    {
        await OpenAsync(3);
        var file = new GitCommitFile("src/a.txt", null, GitFileState.Modified);
        AddDetails(2, file);
        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 3);

        _ui.History.SelectedCommit = _ui.History.Commits[1];
        await Ui.UntilAsync(() => _ui.History.Details.Files.Count == 1);
        _ui.History.Details.SelectedFile = _ui.History.Details.Files[0];
        await Ui.UntilAsync(() => _ui.Diff.Lines.Count > 0);

        Assert.Contains("message 2", _ui.History.Details.Body);
        Assert.Contains("src/a.txt", _ui.Diff.Title);
        Assert.Contains(_ui.Diff.Lines, line => line.IsAdded);
    }

    [Fact]
    public async Task A_new_commit_while_history_is_open_reloads_the_list_and_clears_the_selection()
    {
        await OpenAsync(2);
        AddDetails(2);
        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 2);
        _ui.History.SelectedCommit = _ui.History.Commits[0];
        _ui.H.Git.Log.Insert(0, Commit(3));
        _ui.H.Git.Statuses[Harness.RepoA] = WithHead("head2");

        await _ui.Bar.RefreshCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 3);

        Assert.Equal("commit 3", _ui.History.Commits[0].Subject);
        Assert.Null(_ui.History.SelectedCommit);
    }

    [Fact]
    public async Task A_file_edit_while_history_is_open_does_not_reload_it()
    {
        await OpenAsync(2);
        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 2);
        var calls = _ui.H.Git.LogCalls.Count;
        _ui.H.Git.Statuses[Harness.RepoA] = WithHead("head1", Harness.Modified("x.txt"));

        await _ui.Bar.RefreshCommand.ExecuteAsync(null);
        await Task.Delay(50);

        Assert.Equal(calls, _ui.H.Git.LogCalls.Count);
    }

    [Fact]
    public async Task A_failed_load_is_explained_and_does_not_throw()
    {
        await OpenAsync(2);
        _ui.H.Git.HistoryFailure = new InvalidOperationException("Unable to read the history.");

        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Message is not null);

        Assert.Contains("Could not load history", _ui.History.Message);
        Assert.Empty(_ui.History.Commits);
    }

    [Fact]
    public async Task No_repository_explains_what_to_do()
    {
        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Message is not null);

        Assert.Contains("Open a repository", _ui.History.Message);
    }

    [Fact]
    public async Task A_detached_head_is_noted()
    {
        _ui.H.Git.Log.Add(Commit(1));
        var status = Harness.Status();
        _ui.H.Git.AddRepository(Harness.RepoA, status with { Branch = status.Branch with { Head = "(detached)", HeadId = "h" } });
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);

        Assert.Contains("detached", _ui.History.Note);
    }
}
