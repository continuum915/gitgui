using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>History's filter box: the pause before searching, the newest search winning, the match line, Clear, and what keeps or drops the filter.</summary>
public sealed class HistoryFilterTests
{
    private readonly Ui _ui = new();

    private HistoryViewModel History => _ui.History;

    private HistoryFilterViewModel Filter => _ui.History.Filter;

    private static GitCommitSummary Commit(int n, string subject) =>
        new($"{n:x8}aaaaaaaa", subject, "Ann", new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero).AddMinutes(-n), []);

    private async Task OpenAsync(params string[] subjects)
    {
        for (var n = 0; n < subjects.Length; n++)
        {
            _ui.H.Git.Log.Add(Commit(n, subjects[n]));
        }

        var status = Harness.Status();
        _ui.H.Git.AddRepository(Harness.RepoA, status with { Branch = status.Branch with { HeadId = "head1" } });
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        Filter.Delay = (_, _) => Task.CompletedTask;
        History.IsActive = true;
        await Ui.UntilAsync(() => History.Commits.Count == Math.Min(subjects.Length, HistoryViewModel.PageSize));
    }

    private async Task SearchAsync(string text, int expected)
    {
        Filter.Text = text;
        await Ui.UntilAsync(() => Filter.Query.Text == text.Trim() && History.Commits.Count == expected && Filter.Matches is not null);
    }

    [Fact]
    public async Task Typing_lists_only_commits_whose_message_contains_the_words_in_any_case()
    {
        await OpenAsync("Fix login bug", "Add readme", "login: remember the user");

        await SearchAsync("LOGIN", 2);

        Assert.Equal(["Fix login bug", "login: remember the user"], History.Commits.Select(row => row.Subject));
        Assert.Equal("2 commits match", Filter.Matches);
        Assert.True(Filter.IsFiltering);
        Assert.False(Filter.ShowsGraph);
        Assert.Equal("LOGIN", _ui.H.Git.LogQueries[^1].Text);
    }

    [Fact]
    public async Task The_search_waits_for_typing_to_pause_and_only_the_last_text_is_searched()
    {
        await OpenAsync("alpha", "beta");
        var pauses = new List<TaskCompletionSource>();
        Filter.Delay = (_, token) =>
        {
            var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            token.Register(() => pause.TrySetCanceled());
            pauses.Add(pause);
            return pause.Task;
        };
        var reads = _ui.H.Git.LogCalls.Count;

        Filter.Text = "a";
        Filter.Text = "al";
        Filter.Text = "alp";
        Assert.Equal(reads, _ui.H.Git.LogCalls.Count); // nothing runs while typing

        pauses[^1].SetResult();
        await Ui.UntilAsync(() => History.Commits.Count == 1);

        Assert.Equal(reads + 1, _ui.H.Git.LogCalls.Count);
        Assert.Equal("alp", _ui.H.Git.LogQueries[^1].Text);
        Assert.All(pauses.Take(2), pause => Assert.True(pause.Task.IsCanceled));
    }

    [Fact]
    public async Task A_newer_search_cancels_the_read_still_running_and_only_its_results_show()
    {
        await OpenAsync("alpha", "beta", "gamma");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken older = default;
        _ui.H.Git.HistoryHook = async token =>
        {
            if (_ui.H.Git.LogQueries[^1].Text == "alpha")
            {
                older = token; // only the "alpha" read waits
                await gate.Task.WaitAsync(token);
            }
        };

        Filter.Text = "alpha";
        await Ui.UntilAsync(() => _ui.H.Git.LogQueries[^1].Text == "alpha");
        await SearchAsync("gamma", 1);
        gate.TrySetResult();
        await Task.Delay(50);

        Assert.True(older.IsCancellationRequested);
        Assert.Equal("gamma", Assert.Single(History.Commits).Subject);
    }

    [Fact]
    public async Task More_matches_than_a_page_say_so_and_scrolling_loads_more_matches()
    {
        await OpenAsync([.. Enumerable.Range(0, HistoryViewModel.PageSize + 5).Select(n => $"match {n}"), "other"]);

        await SearchAsync("match", HistoryViewModel.PageSize);

        Assert.Equal("200+ commits match", Filter.Matches);
        await History.LoadMoreCommand.ExecuteAsync(null);
        Assert.Equal(HistoryViewModel.PageSize + 5, History.Commits.Count);
        Assert.Equal("205 commits match", Filter.Matches);
        Assert.Equal((HistoryViewModel.PageSize, HistoryViewModel.PageSize), _ui.H.Git.LogCalls[^1]);
        Assert.Equal("match", _ui.H.Git.LogQueries[^1].Text);
    }

    [Fact]
    public async Task No_match_says_so_instead_of_no_commits_yet()
    {
        await OpenAsync("alpha");

        await SearchAsync("zebra", 0);

        Assert.Equal("No commits match.", Filter.Matches);
        Assert.Null(History.Message);
    }

    [Fact]
    public async Task Clear_lists_everything_again_at_once_and_shows_the_graph()
    {
        await OpenAsync("alpha", "beta");
        await SearchAsync("alpha", 1);
        Filter.Delay = (_, token) => Task.Delay(Timeout.Infinite, token); // Clear must not wait

        Filter.ClearCommand.Execute(null);
        await Ui.UntilAsync(() => History.Commits.Count == 2);

        Assert.Equal(string.Empty, Filter.Text);
        Assert.Null(Filter.Matches);
        Assert.True(Filter.ShowsGraph);
        Assert.Equal(HistoryQuery.Empty, _ui.H.Git.LogQueries[^1]);
    }

    [Fact]
    public async Task The_filter_stays_while_stepping_through_matches()
    {
        await OpenAsync("alpha one", "beta", "alpha two");
        _ui.H.Git.Details[Commit(0, "alpha one").Id] = new GitCommitDetails(Commit(0, "alpha one"), "", []);
        _ui.H.Git.Details[Commit(2, "alpha two").Id] = new GitCommitDetails(Commit(2, "alpha two"), "", []);
        await SearchAsync("alpha", 2);

        History.SelectedCommit = History.Commits[0];
        History.SelectedCommit = History.Commits[1];
        await Ui.UntilAsync(() => History.Details.Subject == "alpha two");

        Assert.Equal("alpha", Filter.Text);
        Assert.Equal(2, History.Commits.Count);
    }

    [Fact]
    public async Task Opening_another_repository_clears_the_filter()
    {
        await OpenAsync("alpha", "beta");
        await SearchAsync("alpha", 1);

        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status() with { Branch = Harness.Status().Branch with { HeadId = "headB" } });
        await _ui.H.Sessions.OpenAsync(Harness.RepoB);
        await Ui.UntilAsync(() => History.Commits.Count == 2);

        Assert.Equal(string.Empty, Filter.Text);
        Assert.False(Filter.IsFiltering);
        Assert.Null(Filter.Matches);
    }

    [Fact]
    public async Task Revealing_a_commit_clears_the_filter_so_it_can_be_found()
    {
        await OpenAsync("alpha", "beta");
        _ui.H.Git.Details[Commit(1, "beta").Id] = new GitCommitDetails(Commit(1, "beta"), "", []);
        await SearchAsync("alpha", 1);

        Assert.True(await History.Reveal.RevealAsync(Commit(1, "beta").Id));

        Assert.Equal("beta", History.SelectedCommit?.Subject);
        Assert.False(Filter.IsFiltering);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  fix login ", "fix login")]
    public void The_box_text_becomes_a_message_search(string text, string? expected)
    {
        Assert.Equal(expected, HistoryFilterViewModel.Parse(text).Text);
    }
}
