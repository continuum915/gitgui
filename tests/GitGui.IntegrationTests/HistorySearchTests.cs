using GitGui.Application.History;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>History's filter against real Git: which commits come back for a query, a page at a time.</summary>
public sealed class HistorySearchTests
{
    private static async Task CommitAsync(TempRepo repo, string file, string message)
    {
        repo.Write(file, Guid.NewGuid().ToString());
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    private static async Task<IReadOnlyList<string>> SubjectsAsync(RealStack stack, HistoryQuery query, int skip = 0, int take = 50)
    {
        var result = await stack.History.LoadPageAsync(new HistoryPageRequest(stack.History.CurrentScope!, skip, take) { Query = query });
        Assert.Equal(HistoryStatus.Loaded, result.Status);
        return [.. result.Value!.Select(commit => commit.Subject)];
    }

    [Fact]
    public async Task Text_finds_commits_whose_message_contains_it_in_any_case()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "a.txt", "Fix Login bug");
        await CommitAsync(repo, "b.txt", "Add readme");
        repo.Write("c.txt", "c");
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", "Tidy up", "-m", "The login form had a typo.");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.Equal(["Tidy up", "Fix Login bug"], await SubjectsAsync(stack, HistoryQuery.Empty with { Text = "login" }));
        Assert.Empty(await SubjectsAsync(stack, HistoryQuery.Empty with { Text = "logout" }));
    }

    [Fact]
    public async Task Text_is_matched_as_typed_not_as_a_pattern()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "a.txt", "Bump to 1.2");
        await CommitAsync(repo, "b.txt", "Bump to 102");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.Equal(["Bump to 1.2"], await SubjectsAsync(stack, HistoryQuery.Empty with { Text = "1.2" }));
        Assert.Empty(await SubjectsAsync(stack, HistoryQuery.Empty with { Text = "Bump [0-9]" }));
    }

    [Fact]
    public async Task Paging_through_filtered_results_returns_every_match_once()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        for (var i = 0; i < 7; i++)
        {
            await CommitAsync(repo, $"m{i}.txt", $"match {i}");
            await CommitAsync(repo, $"o{i}.txt", $"other {i}");
        }

        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var query = HistoryQuery.Empty with { Text = "match" };

        var pages = new List<string>();
        for (var skip = 0; ; skip += 3)
        {
            var page = await SubjectsAsync(stack, query, skip, 3);
            pages.AddRange(page);
            if (page.Count < 3)
            {
                break;
            }
        }

        Assert.Equal(Enumerable.Range(0, 7).Reverse().Select(i => $"match {i}"), pages);
    }

    [Fact]
    public async Task The_empty_query_lists_head_history_as_before()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "a.txt", "second");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.Equal(["second", "initial"], await SubjectsAsync(stack, HistoryQuery.Empty));
    }

    // A commit by an author on a day; the committer date (what since/until read) is set to the same day afterwards.
    private static async Task CommitAsAsync(TempRepo repo, string author, string day, string message)
    {
        repo.Write($"{Guid.NewGuid():N}.txt", "x");
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("-c", $"user.name={author}", "-c", $"user.email={author.Replace(' ', '.').ToLowerInvariant()}@example.com",
            "commit", "-q", "-m", message, $"--date={day}T12:00:00");
    }

    private static async Task<RealStack> DatedRepositoryAsync(TempRepo repo)
    {
        await CommitAsAsync(repo, "Sam Lee", "2026-11-02", "fix login form");
        await CommitAsAsync(repo, "Ann Ito", "2026-11-20", "fix login redirect");
        await CommitAsAsync(repo, "Sam Lee", "2026-11-25", "add readme");
        await CommitAsAsync(repo, "Sam Lee", "2026-11-30", "login: remember the user");
        await repo.GitAsync("rebase", "-q", "--root", "--committer-date-is-author-date");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        return stack;
    }

    [Fact]
    public async Task Author_matches_part_of_the_name_or_email_in_any_case()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = await DatedRepositoryAsync(repo);

        Assert.Equal(["login: remember the user", "add readme", "fix login form"], await SubjectsAsync(stack, HistoryQuery.Empty with { Author = "sam" }));
        Assert.Equal(["fix login redirect"], await SubjectsAsync(stack, HistoryQuery.Empty with { Author = "ANN.ITO@" }));
    }

    [Fact]
    public async Task Since_and_until_include_both_whole_days()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = await DatedRepositoryAsync(repo);

        var window = HistoryQuery.Empty with { Since = new DateOnly(2026, 11, 20), Until = new DateOnly(2026, 11, 25) };

        Assert.Equal(["add readme", "fix login redirect"], await SubjectsAsync(stack, window));
        Assert.Equal(["login: remember the user"], await SubjectsAsync(stack, HistoryQuery.Empty with { Since = new DateOnly(2026, 11, 30) }));
    }

    [Fact]
    public async Task Author_dates_and_words_must_all_match()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = await DatedRepositoryAsync(repo);

        var query = HistoryQuery.Empty with { Author = "sam", Since = new DateOnly(2026, 11, 10), Text = "LOGIN" };

        Assert.Equal(["login: remember the user"], await SubjectsAsync(stack, query));
    }
}
