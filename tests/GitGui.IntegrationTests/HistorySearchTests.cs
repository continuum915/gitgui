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

    private static async Task CommitFileAsync(TempRepo repo, string path, string message, string author = "Test User")
    {
        repo.Write(path, $"{message}\n");
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("-c", $"user.name={author}", "commit", "-q", "-m", message);
    }

    [Fact]
    public async Task A_folder_lists_every_commit_touching_anything_under_it()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitFileAsync(repo, "src/Api/Orders.cs", "orders");
        await CommitFileAsync(repo, "src/Web/Home.cs", "home");
        await CommitFileAsync(repo, "src/Api/Deep/Items.cs", "items");
        await CommitFileAsync(repo, "src/ApiTests/OrdersTests.cs", "tests");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.Equal(["items", "orders"], await SubjectsAsync(stack, HistoryQuery.Empty with { Path = "src/Api" }));
        Assert.Equal(["items", "orders"], await SubjectsAsync(stack, HistoryQuery.Empty with { Path = @"src\Api\" }));
        Assert.Equal(["tests", "items", "home", "orders"], await SubjectsAsync(stack, HistoryQuery.Empty with { Path = "./src" }));
    }

    [Fact]
    public async Task A_single_file_is_followed_across_a_rename()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("docs/guide.md", "# Guide\n\nA long enough body that the rename is detected as one.\nLine three.\nLine four.\n");
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", "write guide");
        await CommitFileAsync(repo, "other.txt", "unrelated");
        await repo.GitAsync("mv", "docs/guide.md", "docs/manual.md");
        await repo.GitAsync("commit", "-q", "-m", "rename guide to manual");
        repo.Write("docs/manual.md", repo.Read("docs/manual.md") + "Line five.\n");
        await repo.GitAsync("commit", "-q", "-am", "extend manual");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.Equal(["extend manual", "rename guide to manual", "write guide"], await SubjectsAsync(stack, HistoryQuery.Empty with { Path = "docs/manual.md" }));
        Assert.Equal(["extend manual", "rename guide to manual", "write guide"], await SubjectsAsync(stack, HistoryQuery.Empty with { Path = "docs" }));
    }

    [Fact]
    public async Task A_file_that_head_no_longer_has_still_lists_its_commits()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitFileAsync(repo, "old.txt", "add old");
        await CommitFileAsync(repo, "new.txt", "add new");
        await repo.GitAsync("rm", "-q", "old.txt");
        await repo.GitAsync("commit", "-q", "-m", "remove old");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.Equal(["remove old", "add old"], await SubjectsAsync(stack, HistoryQuery.Empty with { Path = "old.txt" }));
    }

    [Fact]
    public async Task Path_combines_with_author_and_words()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitFileAsync(repo, "src/Api/Orders.cs", "fix orders", "Sam Lee");
        await CommitFileAsync(repo, "src/Api/Orders.cs", "fix orders again", "Ann Ito");
        await CommitFileAsync(repo, "src/Web/Home.cs", "fix home", "Sam Lee");
        await CommitFileAsync(repo, "src/Api/Items.cs", "add items", "Sam Lee");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.Equal(["fix orders"], await SubjectsAsync(stack, HistoryQuery.Empty with { Path = "src/Api", Author = "sam", Text = "fix" }));
        Assert.Equal(["fix orders again", "fix orders"], await SubjectsAsync(stack, HistoryQuery.Empty with { Path = "src/Api/Orders.cs", Text = "FIX" }));
    }
}
