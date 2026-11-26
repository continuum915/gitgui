using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>Remove lock file: what the warning shows, the refusals, and the removal.</summary>
public sealed class LockFileWorkflowTests
{
    private const string RefLock = "C:/repos/a/.git/refs/remotes/origin/main.lock";

    private readonly Harness _h = new();

    private async Task<RepositorySnapshot> OpenWithLockAsync(string path = RefLock, TimeSpan? age = null)
    {
        var snapshot = await _h.OpenAAsync();
        _h.LockFileDisk.Files[path] = _h.Time.GetUtcNow() - (age ?? TimeSpan.FromMinutes(12));
        return snapshot;
    }

    private static LockFileRequest Request(RepositorySnapshot snapshot, string path) => new(snapshot.Session.Id, snapshot.Revision, path);

    [Fact]
    public async Task The_check_names_the_file_from_the_git_folder_on_and_gives_its_age()
    {
        await OpenWithLockAsync();

        var check = await _h.LockFiles.CheckAsync(RefLock);

        Assert.Null(check.Refusal);
        Assert.Equal(".git/refs/remotes/origin/main.lock", check.Shown);
        Assert.Equal("12 minutes old", check.Age);
    }

    [Fact]
    public async Task A_relative_path_or_backslashes_are_resolved_against_the_repository_root()
    {
        await OpenWithLockAsync("C:/repos/a/.git/index.lock");

        Assert.Null((await _h.LockFiles.CheckAsync(".git/index.lock")).Refusal);
        Assert.Null((await _h.LockFiles.CheckAsync(@"C:\repos\a\.git\index.lock")).Refusal);
    }

    [Theory]
    [InlineData("C:/repos/a/src/main.lock", "src/main.lock is not inside this repository's Git folder")]
    [InlineData("C:/repos/b/.git/index.lock", "C:/repos/b/.git/index.lock is not inside this repository's Git folder")]
    [InlineData("C:/repos/a/.git/../../b/.git/index.lock", "C:/repos/b/.git/index.lock is not inside")]
    [InlineData("C:/repos/a/.git/refs/../../main.lock", "main.lock is not inside")]
    [InlineData("C:/../../index.lock", "C:/../../index.lock is not inside")]
    [InlineData("C:/repos/a/.git", "is not a lock file")]
    [InlineData("C:/repos/a/.git/config", ".git/config is not a lock file")]
    [InlineData("C:/repos/a/.git.lock", ".git.lock is not inside")]
    public async Task A_path_outside_the_git_folder_or_not_a_lock_file_is_refused(string path, string refusal)
    {
        await OpenWithLockAsync(path);

        var check = await _h.LockFiles.CheckAsync(path);
        var snapshot = _h.Sessions.Current!;
        var outcome = await _h.LockFiles.RemoveAsync(Request(snapshot, path));

        Assert.Contains(refusal, check.Refusal);
        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains(refusal, outcome.Message);
        Assert.Empty(_h.LockFileDisk.Deleted);
    }

    [Fact]
    public async Task Nothing_is_offered_or_removed_while_the_app_runs_an_operation()
    {
        var snapshot = await OpenWithLockAsync();

        using (_h.Coordinator.TryBegin("Fetch"))
        {
            var check = await _h.LockFiles.CheckAsync(RefLock);
            var outcome = await _h.LockFiles.RemoveAsync(Request(snapshot, RefLock));

            Assert.Equal("Fetch is running. Wait for it to finish: the lock file may be its own.", check.Refusal);
            Assert.Equal(OperationStatus.Rejected, outcome.Status);
        }

        Assert.Empty(_h.LockFileDisk.Deleted);
    }

    [Fact]
    public async Task Removing_deletes_the_file_and_re_reads_the_status()
    {
        var snapshot = await OpenWithLockAsync();
        var reads = _h.Git.StatusCalls.Count;

        var outcome = await _h.LockFiles.RemoveAsync(Request(snapshot, RefLock));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Removed .git/refs/remotes/origin/main.lock. You can try again now.", outcome.Message);
        Assert.Equal([RefLock], _h.LockFileDisk.Deleted);
        Assert.True(_h.Git.StatusCalls.Count > reads);
        Assert.NotNull(outcome.Snapshot);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Fact]
    public async Task A_lock_in_the_main_repository_folder_of_a_linked_worktree_is_inside_its_git_folders()
    {
        const string shared = "C:/repos/main/.git/refs/remotes/origin/main.lock";
        var snapshot = await OpenWithLockAsync(shared);
        _h.LockFileDisk.GitFolders.Clear();
        _h.LockFileDisk.GitFolders.AddRange(["C:/repos/main/.git/worktrees/a", "../main/.git"]);

        var check = await _h.LockFiles.CheckAsync(shared);
        var outcome = await _h.LockFiles.RemoveAsync(Request(snapshot, shared));

        Assert.Null(check.Refusal);
        Assert.Equal(shared, check.Shown);
        Assert.True(outcome.IsSuccess, outcome.Message);
    }

    [Fact]
    public async Task A_file_that_is_already_gone_is_not_offered()
    {
        var snapshot = await _h.OpenAAsync();

        var check = await _h.LockFiles.CheckAsync(RefLock);
        var outcome = await _h.LockFiles.RemoveAsync(Request(snapshot, RefLock));

        Assert.Equal(".git/refs/remotes/origin/main.lock is no longer there, so there is nothing to remove. You can try again now.", check.Refusal);
        Assert.Equal(OperationStatus.Rejected, outcome.Status);
    }

    [Fact]
    public async Task A_delete_that_fails_is_reported_and_leaves_the_app_usable()
    {
        var snapshot = await OpenWithLockAsync();
        _h.LockFileDisk.DeleteFailure = new InvalidOperationException("The lock file could not be removed: in use.");

        var outcome = await _h.LockFiles.RemoveAsync(Request(snapshot, RefLock));

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Contains("could not be removed", outcome.Message);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Theory]
    [InlineData(0, "less than a minute old")]
    [InlineData(59, "less than a minute old")]
    [InlineData(60, "1 minute old")]
    [InlineData(12 * 60 + 30, "12 minutes old")]
    [InlineData(60 * 60, "1 hour old")]
    [InlineData(5 * 60 * 60, "5 hours old")]
    [InlineData(24 * 60 * 60, "1 day old")]
    [InlineData(3 * 24 * 60 * 60 + 5, "3 days old")]
    public void Age_text_uses_the_largest_whole_unit(int seconds, string expected) =>
        Assert.Equal(expected, LockFileWorkflow.AgeText(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public async Task A_git_failure_that_names_a_lock_file_carries_it_on_the_outcome()
    {
        var snapshot = await _h.OpenAAsync();
        _h.Git.FetchFailure = new GitCommandException("Fetch failed: Git found a lock file.", new GitCommandResult(1, "", "error")) { LockPath = RefLock };

        var outcome = await _h.Fetch.FetchAsync(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision));

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Equal(RefLock, outcome.LockPath);
    }
}
