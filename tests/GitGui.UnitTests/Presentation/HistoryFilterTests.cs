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
        await Ui.UntilAsync(() => History.Commits.Count == Math.Min(_ui.H.Git.Log.Count, HistoryViewModel.PageSize));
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
        Assert.Equal(expected, HistoryFilterText.Parse(text, Today).Query.Text);
    }

    private static readonly DateOnly Today = new(2026, 12, 5); // a Saturday

    [Fact]
    public void Prefixes_and_words_combine_into_one_query()
    {
        var parse = HistoryFilterText.Parse("AUTHOR:sam since:monday login  until:2026-12-04 form", Today);

        Assert.Null(parse.Problem);
        Assert.Equal(HistoryQuery.Empty with { Author = "sam", Since = new DateOnly(2026, 11, 30), Until = new DateOnly(2026, 12, 4), Text = "login form" }, parse.Query);
    }

    [Theory]
    [InlineData("author:\"Sam Lee\" fix", "Sam Lee", "fix")]
    [InlineData("\"fix  login\"", null, "fix  login")]
    [InlineData("ticket:42 author:", null, "ticket:42 author:")]
    [InlineData(@"C:\src", null, @"C:\src")]
    public void Quotes_group_words_and_unknown_prefixes_are_text(string text, string? author, string? words)
    {
        var query = HistoryFilterText.Parse(text, Today).Query;

        Assert.Equal((author, words), (query.Author, query.Text));
    }

    [Fact]
    public void Path_is_a_prefix_and_quotes_keep_spaces()
    {
        var query = HistoryFilterText.Parse("path:\"docs/user guide.md\" author:sam typo", Today).Query;

        Assert.Equal(HistoryQuery.Empty with { Path = "docs/user guide.md", Author = "sam", Text = "typo" }, query);
        Assert.True(query.Filters);
    }

    [Theory]
    [InlineData("2026-11-01", "2026-11-01")]
    [InlineData("today", "2026-12-05")]
    [InlineData("Yesterday", "2026-12-04")]
    [InlineData("saturday", "2026-12-05")]
    [InlineData("monday", "2026-11-30")]
    [InlineData("sunday", "2026-11-29")]
    [InlineData("3 days ago", "2026-12-02")]
    [InlineData("1 day ago", "2026-12-04")]
    [InlineData("2 weeks ago", "2026-11-21")]
    [InlineData("1 month ago", "2026-11-05")]
    [InlineData("2 years ago", "2024-12-05")]
    [InlineData("last week", "2026-11-28")]
    [InlineData("last month", "2026-11-05")]
    [InlineData("last year", "2025-12-05")]
    public void Dates_are_read_as_an_exact_day(string text, string expected)
    {
        Assert.True(HistoryDate.TryParse(text, Today, out var date));
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), date);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("2026-13-45")]
    [InlineData("3 fortnights ago")]
    [InlineData("last decade")]
    [InlineData("5")]
    public void Dates_git_would_guess_at_are_not_understood(string text)
    {
        Assert.False(HistoryDate.TryParse(text, Today, out _));
    }

    [Fact]
    public async Task A_date_that_is_not_understood_is_reported_and_the_list_stays()
    {
        await OpenAsync("alpha", "beta");
        await SearchAsync("alpha", 1);
        var reads = _ui.H.Git.LogCalls.Count;

        Filter.Text = "alpha since:someday";
        await Ui.UntilAsync(() => Filter.Problem is not null);

        Assert.StartsWith("since: doesn't understand \"someday\".", Filter.Problem, StringComparison.Ordinal);
        Assert.Equal(reads, _ui.H.Git.LogCalls.Count);
        Assert.Equal("alpha", Assert.Single(History.Commits).Subject);

        Filter.Text = "alpha since:2000-01-01";
        await Ui.UntilAsync(() => Filter.Problem is null && _ui.H.Git.LogCalls.Count > reads);
        Assert.Equal(new DateOnly(2000, 1, 1), _ui.H.Git.LogQueries[^1].Since);
    }

    [Fact]
    public async Task Author_and_dates_narrow_the_list_together_with_words()
    {
        _ui.H.Git.Log.Add(new GitCommitSummary("c1aaaaaaaaaaaaaa", "fix login", "Sam Lee", new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), []));
        _ui.H.Git.Log.Add(new GitCommitSummary("c2aaaaaaaaaaaaaa", "fix login", "Ann", new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), []));
        _ui.H.Git.Log.Add(new GitCommitSummary("c3aaaaaaaaaaaaaa", "fix login", "Sam Lee", new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero), []));
        _ui.H.Git.Log.Add(new GitCommitSummary("c4aaaaaaaaaaaaaa", "readme", "Sam Lee", new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero), []));
        await OpenAsync();
        Filter.Today = () => Today;

        Filter.Text = "author:sam since:monday login";
        await Ui.UntilAsync(() => Filter.Matches == "1 commit matches");

        Assert.Equal("c1aaaaaaaaaaaaaa", Assert.Single(History.Commits).Summary.Id);
        Assert.Equal(HistoryQuery.Empty with { Author = "sam", Since = new DateOnly(2026, 11, 30), Text = "login" }, _ui.H.Git.LogQueries[^1]);
    }

    [Fact]
    public async Task A_finished_prefix_becomes_a_chip_and_the_words_stay_in_the_box()
    {
        await OpenAsync("alpha");

        Filter.Text = "fix author:sam ";

        Assert.Equal(new HistoryFilterChip("author", "sam"), Assert.Single(Filter.Chips));
        Assert.Equal("fix ", Filter.Text);
        Assert.Equal(string.Empty, Filter.Placeholder);
        await Ui.UntilAsync(() => Filter.Query == HistoryQuery.Empty with { Author = "sam", Text = "fix" });
    }

    [Theory]
    [InlineData("author:sam")] // not finished: no space yet
    [InlineData("since:someday ")] // a date that isn't understood stays text (and is reported)
    [InlineData("ticket:42 ")] // not a prefix
    [InlineData("xauthor:sam ")] // not at a word start
    public void Unfinished_or_unknown_prefixes_stay_text(string text)
    {
        var (chips, remaining) = HistoryFilterText.TakeChips(text, Today);

        Assert.Empty(chips);
        Assert.Equal(text, remaining);
    }

    [Fact]
    public void Quoted_values_and_dates_become_chips_that_write_back_the_same()
    {
        var (chips, remaining) = HistoryFilterText.TakeChips("path:\"docs/user guide.md\" since:monday login", Today);

        Assert.Equal([new HistoryFilterChip("path", "docs/user guide.md"), new HistoryFilterChip("since", "monday")], chips);
        Assert.Equal("login", remaining);
        Assert.Equal("path:\"docs/user guide.md\"", chips[0].Token);
        Assert.Equal("since: monday", chips[1].Label);
    }

    [Fact]
    public async Task A_newer_chip_of_the_same_kind_replaces_the_older()
    {
        await OpenAsync("alpha");

        Filter.Text = "author:sam ";
        Filter.Text = "author:ann ";

        Assert.Equal(new HistoryFilterChip("author", "ann"), Assert.Single(Filter.Chips));
    }

    [Fact]
    public async Task Removing_a_chip_searches_again_at_once_without_it()
    {
        _ui.H.Git.Log.Add(new GitCommitSummary("c1aaaaaaaaaaaaaa", "fix login", "Sam Lee", DateTimeOffset.Now, []));
        _ui.H.Git.Log.Add(new GitCommitSummary("c2aaaaaaaaaaaaaa", "fix login", "Ann", DateTimeOffset.Now, []));
        await OpenAsync();
        Filter.Text = "author:sam login";
        await Ui.UntilAsync(() => Filter.Matches == "1 commit matches");
        Filter.Delay = (_, token) => Task.Delay(Timeout.Infinite, token); // removing must not wait

        Filter.RemoveChipCommand.Execute(Filter.Chips[0]);
        await Ui.UntilAsync(() => Filter.Matches == "2 commits match");

        Assert.Empty(Filter.Chips);
        Assert.Equal(HistoryQuery.Empty with { Text = "login" }, _ui.H.Git.LogQueries[^1]);
    }

    [Fact]
    public async Task Remove_last_takes_the_newest_chip_and_reports_when_there_is_none()
    {
        await OpenAsync("alpha");
        Filter.Text = "author:sam path:src ";

        Assert.True(Filter.RemoveLast());
        Assert.Equal("author", Assert.Single(Filter.Chips).Key);
        Assert.True(Filter.RemoveLast());
        Assert.False(Filter.RemoveLast());
    }

    [Fact]
    public async Task Clear_removes_the_chips_too()
    {
        await OpenAsync("alpha");
        Filter.Text = "author:sam alpha";
        await Ui.UntilAsync(() => Filter.IsFiltering);

        Filter.ClearCommand.Execute(null);

        Assert.Empty(Filter.Chips);
        Assert.False(Filter.HasInput);
        Assert.NotEmpty(Filter.Placeholder);
    }

    [Fact]
    public async Task All_branches_lists_other_branches_commits_and_keeps_the_graph()
    {
        _ui.H.Git.OtherBranchesLog.Add(Commit(-1, "only on a feature branch"));
        await OpenAsync("alpha", "beta");

        Filter.Branches = HistoryBranchesOption.All;
        await Ui.UntilAsync(() => History.Commits.Count == 3);

        Assert.Equal("only on a feature branch", History.Commits[0].Subject);
        Assert.Equal(HistoryBranches.All, _ui.H.Git.LogQueries[^1].Branches);
        Assert.False(Filter.IsFiltering);
        Assert.True(Filter.ShowsGraph);
        Assert.Null(Filter.Matches);
    }

    [Fact]
    public async Task All_branches_combines_with_the_words_and_clear_keeps_it()
    {
        _ui.H.Git.OtherBranchesLog.Add(Commit(-1, "alpha on a feature branch"));
        await OpenAsync("alpha", "beta");
        Filter.Branches = HistoryBranchesOption.All;

        await SearchAsync("alpha", 2);
        Assert.False(Filter.ShowsGraph);

        Filter.ClearCommand.Execute(null);
        await Ui.UntilAsync(() => History.Commits.Count == 3);
        Assert.Equal(HistoryBranchesOption.All, Filter.Branches);
    }

    [Fact]
    public async Task Opening_another_repository_goes_back_to_the_current_branch()
    {
        await OpenAsync("alpha");
        Filter.Branches = HistoryBranchesOption.All;
        await Ui.UntilAsync(() => _ui.H.Git.LogQueries[^1].Branches == HistoryBranches.All);

        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status() with { Branch = Harness.Status().Branch with { HeadId = "headB" } });
        await _ui.H.Sessions.OpenAsync(Harness.RepoB);
        await Ui.UntilAsync(() => _ui.H.Git.LogQueries[^1].Branches == HistoryBranches.Current && History.Commits.Count == 1);

        Assert.Equal(HistoryBranchesOption.Current, Filter.Branches);
    }

    [Fact]
    public async Task Revealing_a_commit_on_another_branch_switches_to_all_branches()
    {
        var elsewhere = Commit(-1, "tagged on a release branch");
        _ui.H.Git.OtherBranchesLog.Add(elsewhere);
        _ui.H.Git.Details[elsewhere.Id] = new GitCommitDetails(elsewhere, "", []);
        await OpenAsync("alpha", "beta");

        Assert.True(await History.Reveal.RevealAsync(elsewhere.Id));

        Assert.Equal(elsewhere.Id, History.SelectedCommit?.Summary.Id);
        Assert.Equal(HistoryBranchesOption.All, Filter.Branches);
    }

    [Fact]
    public async Task A_commit_no_branch_has_is_reported_and_the_dropdown_goes_back()
    {
        await OpenAsync("alpha");

        Assert.False(await History.Reveal.RevealAsync("ffffffffffffffff"));

        Assert.Equal("fffffff is not on any branch, remote branch or tag.", _ui.State.Message);
        Assert.Equal(HistoryBranchesOption.Current, Filter.Branches);
    }

    [Fact]
    public async Task A_commit_past_the_page_limit_keeps_the_current_branch_and_says_how_far_it_looked()
    {
        await OpenAsync([.. Enumerable.Range(0, (HistoryReveal.MaxPages * HistoryViewModel.PageSize) + 5).Select(n => $"c{n}")]);

        Assert.False(await History.Reveal.RevealAsync("ffffffffffffffff"));

        Assert.StartsWith("fffffff is not in the first 2,000 commits of ", _ui.State.Message, StringComparison.Ordinal);
        Assert.Equal(HistoryBranchesOption.Current, Filter.Branches);
        Assert.DoesNotContain(_ui.H.Git.LogQueries, query => query.Branches == HistoryBranches.All);
    }

    private void AddDetails(params string[] subjects)
    {
        foreach (var commit in _ui.H.Git.Log.Concat(_ui.H.Git.OtherBranchesLog).Where(commit => subjects.Contains(commit.Subject)))
        {
            _ui.H.Git.Details[commit.Id] = new GitCommitDetails(commit, "", []);
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public async Task A_commit_id_selects_that_commit_instead_of_filtering(int length)
    {
        await OpenAsync("alpha", "beta", "gamma");
        AddDetails("beta");
        var beta = History.Commits[1].Summary.Id;

        Filter.Text = $" {beta[..length].ToUpperInvariant()} ";
        await Ui.UntilAsync(() => History.SelectedCommit?.Summary.Id == beta);

        Assert.Equal(3, History.Commits.Count);
        Assert.Equal(string.Empty, Filter.Text);
        Assert.False(Filter.IsFiltering);
        Assert.DoesNotContain(_ui.H.Git.LogQueries, query => query.Text is not null);
    }

    [Fact]
    public async Task Hex_that_names_no_commit_is_searched_for_as_words()
    {
        await OpenAsync("alpha", "fix cafe menu", "gamma");

        await SearchAsync("cafe", 1);

        Assert.Equal("fix cafe menu", History.Commits[0].Subject);
        Assert.Null(History.SelectedCommit);
    }

    [Fact]
    public async Task Hex_with_chips_is_searched_for_as_words()
    {
        await OpenAsync("alpha", "beta");
        var beta = History.Commits[1].Summary.Id;

        Filter.Text = $"author:ann {beta[..8]}";
        await Ui.UntilAsync(() => Filter.Query.Text == beta[..8]);

        Assert.Null(History.SelectedCommit);
    }

    [Fact]
    public async Task A_commit_id_on_another_branch_is_found_in_all_branches()
    {
        _ui.H.Git.OtherBranchesLog.Add(Commit(-1, "on a feature branch"));
        await OpenAsync("alpha");
        AddDetails("on a feature branch");

        Filter.Text = Commit(-1, "x").Id[..10];
        await Ui.UntilAsync(() => History.SelectedCommit?.Subject == "on a feature branch");

        Assert.Equal(HistoryBranchesOption.All, Filter.Branches);
    }
}
