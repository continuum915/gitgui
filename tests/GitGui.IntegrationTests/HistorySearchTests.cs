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
}
