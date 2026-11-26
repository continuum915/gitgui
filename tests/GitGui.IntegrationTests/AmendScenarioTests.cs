using GitGui.Application.Commit;
using GitGui.Application.Operations;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary><c>git commit --amend</c> through the commit workflow, and what the Amend checkbox reads.</summary>
public sealed class AmendScenarioTests
{
    private static Task<OperationOutcome> AmendAsync(RealStack stack, string summary, string body = "") =>
        stack.Commits.CommitAsync(new CommitRequest(stack.Sessions.Current!.Session.Id, stack.Sessions.Current.Revision, summary, body) { Amend = true });

    private static async Task<string> HeadAsync(TempRepo repo, string format) => (await repo.GitAsync("log", "-1", $"--format={format}")).Trim();

    [Fact]
    public async Task Rewording_with_nothing_staged_keeps_the_tree_and_parent_and_changes_the_message()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("a.txt", "a\n");
        await repo.GitAsync("add", "a.txt");
        await repo.GitAsync("commit", "-q", "-m", "Fix rouding");
        var (tree, parent, old) = (await HeadAsync(repo, "%T"), await HeadAsync(repo, "%P"), await HeadAsync(repo, "%h"));
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await AmendAsync(stack, "Fix rounding", "Banker's rounding for transfers.");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Matches($"^Amended {old} → [0-9a-f]{{7,}} on main$", outcome.Message);
        Assert.Equal("Fix rounding\n\nBanker's rounding for transfers.", await HeadAsync(repo, "%B"));
        Assert.Equal((tree, parent), (await HeadAsync(repo, "%T"), await HeadAsync(repo, "%P")));
        Assert.Equal("2", (await repo.GitAsync("rev-list", "--count", "HEAD")).Trim());
    }

    [Fact]
    public async Task Staged_files_are_added_to_the_last_commit_and_the_author_is_kept()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("config", "user.name", "Someone Else");
        repo.Write("b.txt", "b\n");
        await repo.GitAsync("add", "b.txt");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await AmendAsync(stack, "initial, with b");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Contains("b.txt", await repo.GitAsync("show", "--name-only", "--format=", "HEAD"));
        Assert.Equal("Test User", await HeadAsync(repo, "%an"));
        Assert.Equal("1", (await repo.GitAsync("rev-list", "--count", "HEAD")).Trim());
    }

    [Fact]
    public async Task Amending_a_merge_commit_keeps_both_parents()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("switch", "-q", "-c", "side");
        repo.Write("side.txt", "s\n");
        await repo.GitAsync("add", "side.txt");
        await repo.GitAsync("commit", "-q", "-m", "side");
        await repo.GitAsync("switch", "-q", "main");
        await repo.GitAsync("merge", "-q", "--no-ff", "-m", "Merge side", "side");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.True((await AmendAsync(stack, "Merge branch side")).IsSuccess);

        Assert.Equal(2, (await HeadAsync(repo, "%P")).Split(' ').Length);
        Assert.Equal("Merge branch side", await HeadAsync(repo, "%s"));
    }

    [Fact]
    public async Task The_checkbox_reads_the_last_commit_and_where_it_was_pushed()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("commit", "-q", "--allow-empty", "-m", "Pushed summary", "-m", "Pushed body");
        await local.GitAsync("push", "-q");
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(local.Root);

        var pushed = await stack.Commits.LoadAmendAsync(snapshot);

        Assert.NotNull(pushed);
        Assert.Equal(("Pushed summary", "Pushed body"), (pushed.Commit.Summary, pushed.Commit.Body));
        Assert.Equal(await HeadAsync(local, "%H"), pushed.Commit.Id);
        Assert.Equal(["origin/main"], pushed.RemoteBranches);

        await local.GitAsync("commit", "-q", "--allow-empty", "-m", "Local only");
        var unpushed = await stack.Commits.LoadAmendAsync(await stack.OpenAsync(local.Root));
        Assert.False(unpushed!.IsPushed);
    }

    [Fact]
    public async Task A_branch_with_no_commits_has_nothing_to_amend()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("first.txt", "x\n");
        await repo.GitAsync("add", "first.txt");
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(repo.Root);

        Assert.Null(await stack.Commits.LoadAmendAsync(snapshot));
        var outcome = await AmendAsync(stack, "first");
        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("There is no commit to amend yet.", outcome.Message);
    }
}
