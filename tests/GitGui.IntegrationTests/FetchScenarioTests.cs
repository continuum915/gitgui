using GitGui.Domain.Git;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Fetch through the real application stack against a local bare remote.</summary>
public sealed class FetchScenarioTests
{
    private static async Task<OperationOutcome> FetchAsync(RealStack stack)
    {
        var current = stack.Sessions.Current!;
        return await stack.Fetch.FetchAsync(new RemoteActionRequest(current.Session.Id, current.Revision));
    }

    [Fact]
    public async Task Fetch_brings_in_new_remote_commits_without_touching_the_working_tree()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using var other = await TempRepo.CloneAsync(origin);
        other.Write("theirs.txt", "from someone else\n");
        await other.GitAsync("add", ".");
        await other.GitAsync("commit", "-q", "-m", "their change");
        await other.GitAsync("push", "-q");
        local.Write("mine.txt", "uncommitted\n");
        var stack = new RealStack();
        var before = await stack.OpenAsync(local.Root);
        Assert.Equal(0, before.Status.Branch.BehindBy);
        var headBefore = (await local.GitAsync("rev-parse", "HEAD")).Trim();

        var outcome = await FetchAsync(stack);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(1, stack.Sessions.Current!.Status.Branch.BehindBy);
        Assert.Equal("Fetched origin · 1 branch updated", outcome.Message);
        Assert.Equal("Fetched origin · no new commits", (await FetchAsync(stack)).Message);
        Assert.Equal(headBefore, (await local.GitAsync("rev-parse", "HEAD")).Trim());
        Assert.False(local.Exists("theirs.txt"));
        Assert.Equal("uncommitted\n", local.Read("mine.txt"));
    }

    [Fact]
    public async Task Fetch_in_a_repository_without_a_remote_is_rejected_with_guidance()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await FetchAsync(stack);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("no remote", outcome.Message);
    }

    [Fact]
    public async Task Fetch_from_a_missing_remote_fails_with_an_actionable_message_and_details()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        await local.GitAsync("remote", "set-url", "origin", Path.Combine(Path.GetTempPath(), "gitgui-no-such-remote"));
        origin.Dispose();
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await FetchAsync(stack);

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Contains("Fetch failed", outcome.Message);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Details));
        Assert.False(stack.Coordinator.IsBusy);
    }

    // A cancel re-reads the status straight away, so counts are right and writes are not blocked.
    [Fact]
    public async Task A_fetch_cancelled_while_receiving_re_reads_status_so_ahead_and_behind_are_right_without_refresh()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using (var other = await TempRepo.CloneAsync(origin))
        {
            await RemoteProgress.CommitRandomFilesAsync(other);
            await other.GitAsync("push", "-q");
        }

        await RemoteProgress.HoldPackAfterOneMegabyteAsync(local, origin);
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(local.Root);
        Assert.Equal((0, 0), (snapshot.Status.Branch.AheadBy, snapshot.Status.Branch.BehindBy));
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new ProgressRecorder(report =>
        {
            if (report is { Remote: true, Phase: "Holding the pack…" })
            {
                held.TrySetResult();
            }
        });

        var running = stack.Fetch.FetchAsync(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision, progress));
        await held.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // A commit made in a terminal while the fetch runs: only a fresh status read after the cancel shows it.
        local.Write("mine.txt", "mine\n");
        await local.GitAsync("add", ".");
        await local.GitAsync("commit", "-q", "-m", "mine");
        Assert.True(stack.Coordinator.CancelActive());
        var outcome = await running.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.StartsWith("Fetch was cancelled. Your branches and files are unchanged;", outcome.Message);
        Assert.True(outcome.SuggestsFetch);
        Assert.Contains(progress.Reports, report => report is { Remote: false, Phase: "Receiving objects" });
        Assert.False(stack.Coordinator.IsBusy);
        var current = stack.Sessions.Current!;
        Assert.False(current.IsStale);
        Assert.Equal((1, 0), (current.Status.Branch.AheadBy, current.Status.Branch.BehindBy));
        Assert.Empty(RemoteProgress.TempPackFiles(local));

        // Writes are not blocked: fetching again (now without the hold) completes and finds the remote's commit.
        await local.GitAsync("config", "--unset", "remote.origin.uploadpack");
        var again = await FetchAsync(stack);
        Assert.True(again.IsSuccess, again.Message);
        Assert.Equal(1, stack.Sessions.Current!.Status.Branch.BehindBy);
    }

    // The service streams --progress output and cleans up after a cancel.

    [Fact]
    public async Task Fetch_reports_the_servers_phases_then_receiving_in_order()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using (var other = await TempRepo.CloneAsync(origin))
        {
            await RemoteProgress.CommitRandomFilesAsync(other);
            await other.GitAsync("push", "-q");
        }

        var progress = new ProgressRecorder();

        var updated = await RemoteProgress.Service.FetchAsync(local.Root, progress, local.Executable);

        Assert.Equal(1, updated);
        var counting = progress.Last(report => report is { Remote: true, Phase: "Counting objects" });
        var compressing = progress.Last(report => report is { Remote: true, Phase: "Compressing objects" });
        var receiving = progress.First(report => report is { Remote: false, Phase: "Receiving objects" });
        Assert.True(counting >= 0 && counting < compressing && compressing < receiving, string.Join(" | ", progress.Reports));
        Assert.All(progress.Reports.Where(report => report.Remote), report => Assert.Equal("origin", report.RemoteName));
        Assert.Contains(progress.Reports, report => report is { Phase: "Receiving objects", Percent: 100, Done: 123, Total: 123 });
        Assert.Contains(progress.Reports, report => report is { Phase: "Receiving objects", Transferred: not null, Rate: not null });
    }

    [Fact]
    public async Task Cancelling_while_receiving_removes_the_new_temporary_pack_and_leaves_the_refs_unchanged()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using (var other = await TempRepo.CloneAsync(origin))
        {
            await RemoteProgress.CommitRandomFilesAsync(other);
            await other.GitAsync("push", "-q");
        }

        await RemoteProgress.HoldPackAfterOneMegabyteAsync(local, origin);
        var older = Path.Combine(local.Root, ".git", "objects", "pack", "tmp_pack_older");
        File.WriteAllText(older, "left by an earlier run");
        var trackingBefore = (await local.GitAsync("rev-parse", "refs/remotes/origin/main")).Trim();
        using var cancel = new CancellationTokenSource();
        string[] whileHeld = [];
        var progress = new ProgressRecorder(report =>
        {
            if (report is { Remote: true, Phase: "Holding the pack…" })
            {
                whileHeld = RemoteProgress.TempPackFiles(local);
                cancel.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RemoteProgress.Service.FetchAsync(local.Root, progress, local.Executable, cancel.Token));

        Assert.Contains(progress.Reports, report => report is { Remote: false, Phase: "Receiving objects" });
        Assert.Equal(2, whileHeld.Length); // the older one and the one this fetch was writing
        Assert.Equal([older], RemoteProgress.TempPackFiles(local));
        Assert.Equal(trackingBefore, (await local.GitAsync("rev-parse", "refs/remotes/origin/main")).Trim());
    }

    [Fact]
    public async Task A_stale_remote_tracking_lock_fails_the_fetch_and_names_the_lock_file()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using (var other = await TempRepo.CloneAsync(origin))
        {
            other.Write("theirs.txt", "theirs\n");
            await other.GitAsync("add", ".");
            await other.GitAsync("commit", "-q", "-m", "their change");
            await other.GitAsync("push", "-q");
        }

        local.Write(".git/refs/remotes/origin/main.lock", "");

        var failure = await Assert.ThrowsAsync<GitCommandException>(() =>
            RemoteProgress.Service.FetchAsync(local.Root, null, local.Executable));

        Assert.Equal(
            "Fetch failed: Git found a lock file (.git/refs/remotes/origin/main.lock). Another Git program may be running, or it was left behind.",
            failure.Message);
        Assert.NotNull(failure.LockPath);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(local.Root, ".git", "refs", "remotes", "origin", "main.lock")),
            Path.GetFullPath(failure.LockPath!),
            ignoreCase: true);
    }

    // Remove lock file clears the way and the next fetch succeeds.
    [Fact]
    public async Task Removing_a_stale_remote_tracking_lock_lets_the_next_fetch_succeed()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using (var other = await TempRepo.CloneAsync(origin))
        {
            other.Write("theirs.txt", "theirs\n");
            await other.GitAsync("add", ".");
            await other.GitAsync("commit", "-q", "-m", "their change");
            await other.GitAsync("push", "-q");
        }

        local.Write(".git/refs/remotes/origin/main.lock", "");
        File.SetLastWriteTimeUtc(Path.Combine(local.Root, ".git", "refs", "remotes", "origin", "main.lock"), DateTime.UtcNow.AddHours(-3));
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var failed = await FetchAsync(stack);
        Assert.Equal(OperationStatus.Failed, failed.Status);
        Assert.NotNull(failed.LockPath);

        var check = await stack.LockFiles.CheckAsync(failed.LockPath!);
        Assert.Null(check.Refusal);
        Assert.Equal(".git/refs/remotes/origin/main.lock", check.Shown);
        Assert.Equal("3 hours old", check.Age);

        var current = stack.Sessions.Current!;
        var removed = await stack.LockFiles.RemoveAsync(new LockFileRequest(current.Session.Id, current.Revision, failed.LockPath!));
        Assert.True(removed.IsSuccess, removed.Message);
        Assert.False(local.Exists(".git/refs/remotes/origin/main.lock"));

        var fetched = await FetchAsync(stack);
        Assert.True(fetched.IsSuccess, fetched.Message);
        Assert.Equal(1, stack.Sessions.Current!.Status.Branch.BehindBy);
    }

    [Fact]
    public async Task Remove_lock_file_refuses_a_lock_outside_the_git_folder_and_a_file_that_is_not_a_lock()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("build.lock", "");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outside = await stack.LockFiles.CheckAsync(Path.Combine(repo.Root, ".git", "..", "build.lock"));
        var config = await stack.LockFiles.CheckAsync(".git/config");

        Assert.Equal("build.lock is not inside this repository's Git folder, so the app will not remove it.", outside.Refusal);
        Assert.Equal(".git/config is not a lock file (Git's lock files end in .lock), so the app will not remove it.", config.Refusal);
        Assert.True(repo.Exists("build.lock"));
    }
}
