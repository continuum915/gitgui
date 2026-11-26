using GitGui.Application.Operations;
using GitGui.Application.Stashes;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>List, look inside, save, restore and drop through the real stack.</summary>
public sealed class StashScenarioTests
{
    private static async Task<(TempRepo Repo, RealStack Stack)> OpenAsync()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        return (repo, stack);
    }

    private static async Task<IReadOnlyList<GitStash>> ListAsync(RealStack stack)
    {
        var result = await stack.Stashes.LoadAsync(stack.Stashes.CurrentScope!);
        Assert.Equal(StashReadStatus.Loaded, result.Status);
        return result.Value!;
    }

    private static Task<OperationOutcome> SaveAsync(RealStack stack, string? message = null, bool includeUntracked = true)
    {
        var current = stack.Sessions.Current!;
        return stack.StashChanges.SaveAsync(new SaveStashRequest(current.Session.Id, current.Revision, message, includeUntracked));
    }

    private static StashRequest Request(RealStack stack, GitStash stash)
    {
        var current = stack.Sessions.Current!;
        return new StashRequest(current.Session.Id, current.Revision, stash);
    }

    private static async Task<int> StashCountAsync(TempRepo repo) =>
        (await repo.TryGitAsync("rev-parse", "--verify", "--quiet", "refs/stash")).ExitCode != 0
            ? 0
            : (await repo.GitAsync("stash", "list")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

    [Fact]
    public async Task A_repository_without_stashes_lists_none()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;

        Assert.Empty(await ListAsync(stack));
    }

    [Fact]
    public async Task Saving_stashes_tracked_and_untracked_changes_and_leaves_a_clean_working_tree()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# changed\n");
        repo.Write("new.txt", "new file\n");
        await stack.Sessions.RefreshAsync();

        var outcome = await SaveAsync(stack, "half-done login");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Stashed 2 files · the working tree is clean", outcome.Message);
        Assert.Empty(stack.Sessions.Current!.Status.Files);
        var stash = Assert.Single(await ListAsync(stack));
        Assert.Equal((0, "half-done login", "main"), (stash.Index, stash.Message, stash.Branch));
        Assert.NotNull(stash.UntrackedId);
    }

    [Fact]
    public async Task Without_untracked_files_they_stay_and_git_s_default_message_is_shortened()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# changed\n");
        repo.Write("new.txt", "new file\n");
        await stack.Sessions.RefreshAsync();

        var outcome = await SaveAsync(stack, includeUntracked: false);

        Assert.Equal("Stashed 1 file · 1 untracked file was left in place", outcome.Message);
        Assert.True(repo.Exists("new.txt"));
        var stash = Assert.Single(await ListAsync(stack));
        Assert.Equal("WIP on main", stash.Message);
        Assert.StartsWith("WIP on main: ", stash.Subject);
        Assert.Null(stash.UntrackedId);
    }

    [Fact]
    public async Task Nothing_to_save_is_refused()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("new.txt", "new file\n");
        await stack.Sessions.RefreshAsync();

        var clean = await SaveAsync(stack, includeUntracked: false);

        Assert.Equal(OperationStatus.Rejected, clean.Status);
        Assert.Contains("Include untracked files", clean.Message);
        Assert.Equal(0, await StashCountAsync(repo));
    }

    [Fact]
    public async Task A_repository_with_no_commits_is_refused()
    {
        using var repo = await TempRepo.CreateAsync();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        repo.Write("a.txt", "a\n");
        await stack.Sessions.RefreshAsync();

        var outcome = await SaveAsync(stack);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("no commits yet", outcome.Message);
        Assert.Empty(await ListAsync(stack));
    }

    [Fact]
    public async Task The_detail_lists_changed_and_untracked_files_and_their_diffs()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# readme\nmore\n");
        repo.Write("notes/new.txt", "brand new\n");
        await stack.Sessions.RefreshAsync();
        await SaveAsync(stack);
        var stash = Assert.Single(await ListAsync(stack));

        var details = (await stack.Stashes.LoadDetailsAsync(stack.Stashes.CurrentScope!, stash)).Value!;

        Assert.Equal(
            [("README.md", false, GitFileState.Modified), ("notes/new.txt", true, GitFileState.Added)],
            details.Files.Select(file => (file.File.Path, file.IsUntracked, file.File.State)));
        Assert.Equal((1, 0), (details.Files[0].File.Added, details.Files[0].File.Deleted));

        var tracked = (await stack.Stashes.LoadFileDiffAsync(stack.Stashes.CurrentScope!, details.Files[0])).Value!;
        var untracked = (await stack.Stashes.LoadFileDiffAsync(stack.Stashes.CurrentScope!, details.Files[1])).Value!;
        Assert.Contains("+more", tracked.Text);
        Assert.Contains("+brand new", untracked.Text);
    }

    [Fact]
    public async Task Pop_restores_the_changes_and_removes_the_stash()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# changed\n");
        repo.Write("new.txt", "new file\n");
        await stack.Sessions.RefreshAsync();
        await SaveAsync(stack, "work");
        var stash = Assert.Single(await ListAsync(stack));

        var outcome = await stack.StashChanges.PopAsync(Request(stack, stash));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Restored 'work' · the stash was removed", outcome.Message);
        Assert.Equal("# changed\n", repo.Read("README.md"));
        Assert.Equal("new file\n", repo.Read("new.txt"));
        Assert.Equal(0, await StashCountAsync(repo));
    }

    [Fact]
    public async Task Apply_restores_the_changes_and_keeps_the_stash()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# changed\n");
        await stack.Sessions.RefreshAsync();
        await SaveAsync(stack, "work");
        var stash = Assert.Single(await ListAsync(stack));

        var outcome = await stack.StashChanges.ApplyAsync(Request(stack, stash));

        Assert.Equal("Restored 'work' · the stash was kept", outcome.Message);
        Assert.Equal("# changed\n", repo.Read("README.md"));
        Assert.Equal(1, await StashCountAsync(repo));
    }

    [Fact]
    public async Task A_conflicting_pop_keeps_the_stash_and_warns()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# stashed line\n");
        await stack.Sessions.RefreshAsync();
        await SaveAsync(stack, "work");
        repo.Write("README.md", "# committed line\n");
        await repo.GitAsync("commit", "-q", "-am", "conflicting");
        await stack.Sessions.RefreshAsync();
        var stash = Assert.Single(await ListAsync(stack));

        var outcome = await stack.StashChanges.PopAsync(Request(stack, stash));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Restored 'work' with conflicts", outcome.Message);
        Assert.Contains("The stash was kept", Assert.Single(outcome.WarningList));
        Assert.True(stack.Sessions.Current!.Status.HasConflicts);
        Assert.Equal(1, await StashCountAsync(repo));
    }

    [Fact]
    public async Task A_pop_that_would_overwrite_local_changes_is_refused_and_changes_nothing()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# stashed\n");
        await stack.Sessions.RefreshAsync();
        await SaveAsync(stack, "work");
        repo.Write("README.md", "# local edit\n");
        await stack.Sessions.RefreshAsync();
        var stash = Assert.Single(await ListAsync(stack));

        var outcome = await stack.StashChanges.PopAsync(Request(stack, stash));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("Nothing was changed", outcome.Message);
        Assert.NotNull(outcome.Details);
        Assert.Equal("# local edit\n", repo.Read("README.md"));
        Assert.Equal(1, await StashCountAsync(repo));
    }

    [Fact]
    public async Task A_pop_whose_untracked_file_now_exists_keeps_the_stash_and_the_local_file()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("new.txt", "stashed\n");
        await stack.Sessions.RefreshAsync();
        await SaveAsync(stack, "work");
        repo.Write("new.txt", "made again\n");
        await stack.Sessions.RefreshAsync();
        var stash = Assert.Single(await ListAsync(stack));

        var outcome = await stack.StashChanges.PopAsync(Request(stack, stash));

        Assert.False(outcome.IsSuccess);
        Assert.Equal("made again\n", repo.Read("new.txt"));
        Assert.Equal(1, await StashCountAsync(repo));
    }

    [Fact]
    public async Task Drop_removes_the_stash_and_the_message_brings_it_back()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# changed\n");
        await stack.Sessions.RefreshAsync();
        await SaveAsync(stack, "say \"hi\"");
        var stash = Assert.Single(await ListAsync(stack));

        var outcome = await stack.StashChanges.DropAsync(Request(stack, stash));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(0, await StashCountAsync(repo));
        Assert.Contains(stash.Id, outcome.Message);

        await repo.GitAsync("stash", "store", "-m", stash.Subject, stash.Id);
        var back = Assert.Single(await ListAsync(stack));
        Assert.Equal((stash.Id, "say \"hi\""), (back.Id, back.Message));
    }

    [Fact]
    public async Task A_stash_that_moved_since_the_user_saw_it_is_not_dropped()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# first\n");
        await stack.Sessions.RefreshAsync();
        await SaveAsync(stack, "first");
        var seen = Assert.Single(await ListAsync(stack));

        // Another tool stashes on top: stash@{0} is now a different stash.
        repo.Write("README.md", "# second\n");
        await repo.GitAsync("stash", "push", "-q", "-m", "second");
        await stack.Sessions.RefreshAsync();

        var outcome = await stack.StashChanges.DropAsync(Request(stack, seen));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("stash list changed", outcome.Message);
        Assert.Equal(2, await StashCountAsync(repo));
    }

    [Fact]
    public async Task The_discard_backup_is_listed_as_a_backup()
    {
        var (repo, stack) = await OpenAsync();
        using var _ = repo;
        repo.Write("README.md", "# changed\n");
        var id = (await repo.GitAsync("stash", "create")).Trim();
        await repo.GitAsync("stash", "store", "-m", GitStash.BackupMessage, id);
        await stack.Sessions.RefreshAsync();

        var stash = Assert.Single(await ListAsync(stack));

        Assert.True(stash.IsBackup);
        Assert.Null(stash.Branch);
    }
}
