using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Switching with local changes in the way, through the real stack: blockers, stash, switch, re-apply.</summary>
public sealed class BranchSwitchStashScenarioTests
{
    private static async Task<OperationOutcome> SwitchAsync(RealStack stack, string name, SwitchStash stash)
    {
        var current = stack.Sessions.Current!;
        return await stack.BranchChanges.SwitchAsync(new SwitchBranchRequest(current.Session.Id, current.Revision, name) { Stash = new SwitchStashChoice(stash) });
    }

    private static async Task<string> HeadAsync(TempRepo repo) => (await repo.GitAsync("rev-parse", "--abbrev-ref", "HEAD")).Trim();

    private static async Task<string> StashListAsync(TempRepo repo) => (await repo.GitAsync("stash", "list")).Trim();

    /// <summary>main and topic differ in README.md and other.txt; notes.txt is the same on both.</summary>
    private static async Task<TempRepo> DivergedAsync()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("notes.txt", "notes\n");
        repo.Write("other.txt", "other\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "files");
        await repo.GitAsync("switch", "-q", "-c", "topic");
        repo.Write("README.md", "# readme\nfrom topic\n");
        repo.Write("other.txt", "other on topic\n");
        await repo.GitAsync("commit", "-q", "-a", "-m", "topic edit");
        await repo.GitAsync("switch", "-q", "main");
        return repo;
    }

    [Fact]
    public async Task Blockers_are_only_the_changed_files_that_differ_on_the_target()
    {
        using var repo = await DivergedAsync();
        repo.Write("README.md", "my edit\n");
        repo.Write("notes.txt", "my notes\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var blockers = await stack.BranchChanges.BlockersAsync(stack.Sessions.Current!, "topic");

        Assert.Equal(["README.md"], blockers.Select(file => file.Path));
    }

    [Fact]
    public async Task Reapply_switches_and_brings_a_non_clashing_edit_back_with_staging_kept_and_no_stash_left()
    {
        using var repo = await DivergedAsync();
        repo.Write("other.txt", "other on topic\n"); // the same text topic has: stashing lets the switch go ahead
        repo.Write("notes.txt", "my notes\n");
        await repo.GitAsync("add", "notes.txt");
        repo.Write("untracked.txt", "new\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await SwitchAsync(stack, "topic", SwitchStash.Reapply);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("topic", await HeadAsync(repo));
        Assert.Equal("my notes\n", repo.Read("notes.txt"));
        Assert.Equal("new\n", repo.Read("untracked.txt"));
        Assert.Contains("M  notes.txt", await repo.GitAsync("status", "--porcelain"));
        Assert.Equal(string.Empty, await StashListAsync(repo));
        Assert.EndsWith("your changes were stashed and re-applied", outcome.Message);
    }

    [Fact]
    public async Task A_clashing_edit_switches_then_conflicts_and_the_stash_is_kept()
    {
        using var repo = await DivergedAsync();
        repo.Write("README.md", "my precious local edit\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await SwitchAsync(stack, "topic", SwitchStash.Reapply);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Contains("conflicted", outcome.Message);
        Assert.Equal("topic", await HeadAsync(repo));
        Assert.Contains("my precious local edit", repo.Read("README.md"));
        Assert.Contains("GitGui: automatic stash on switch to topic", await StashListAsync(repo));
        Assert.Contains(stack.Sessions.Current!.Status.Files, file => file.IsUnmerged);
    }

    [Fact]
    public async Task Keep_switches_with_a_clean_tree_and_leaves_the_stash()
    {
        using var repo = await DivergedAsync();
        repo.Write("README.md", "my edit\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await SwitchAsync(stack, "topic", SwitchStash.Keep);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("# readme\nfrom topic\n", repo.Read("README.md"));
        Assert.Empty(stack.Sessions.Current!.Status.Files);
        Assert.Contains("GitGui: automatic stash on switch to topic", await StashListAsync(repo));
    }

    [Fact]
    public async Task A_locked_index_refuses_and_nothing_is_lost()
    {
        using var repo = await DivergedAsync();
        repo.Write("README.md", "my edit\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var current = stack.Sessions.Current!;
        File.WriteAllText(Path.Combine(repo.Root, ".git", "index.lock"), string.Empty); // the switch cannot take the index

        try
        {
            var outcome = await stack.BranchChanges.SwitchAsync(new SwitchBranchRequest(current.Session.Id, current.Revision, "topic") { Stash = SwitchStashChoice.Reapply });

            Assert.False(outcome.IsSuccess);
            Assert.Equal("main", await HeadAsync(repo));
        }
        finally
        {
            File.Delete(Path.Combine(repo.Root, ".git", "index.lock"));
        }

        // The stash push itself needs the index too, so with the lock in place nothing was stashed at all.
        Assert.Equal("my edit\n", repo.Read("README.md"));
        Assert.Equal(string.Empty, await StashListAsync(repo));
    }

    [Fact]
    public async Task Untracked_files_left_out_stay_in_the_working_tree_and_out_of_the_stash()
    {
        using var repo = await DivergedAsync();
        repo.Write("README.md", "my edit\n");
        repo.Write("scratch.txt", "mine\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var current = stack.Sessions.Current!;

        var outcome = await stack.BranchChanges.SwitchAsync(new SwitchBranchRequest(current.Session.Id, current.Revision, "topic") { Stash = new SwitchStashChoice(SwitchStash.Keep, IncludeUntracked: false) });

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("mine\n", repo.Read("scratch.txt"));
        Assert.DoesNotContain("scratch.txt", await repo.GitAsync("stash", "show", "--include-untracked", "--name-only", "stash@{0}"));
    }
}
