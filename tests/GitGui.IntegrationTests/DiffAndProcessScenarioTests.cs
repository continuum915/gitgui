using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

public sealed class DiffAndProcessScenarioTests
{
    [Fact]
    public async Task An_untracked_file_shows_as_an_all_added_diff()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("new.txt", "line one\nline two\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var diff = await stack.DiffAsync("new.txt", GitDiffSide.WorkingTree);

        Assert.Equal(GitDiffKind.Text, diff.Kind);
        Assert.Contains("+line one", diff.Text);
        Assert.Contains("+line two", diff.Text);
    }

    [Fact]
    public async Task A_staged_new_file_in_a_repository_without_commits_has_a_staged_diff()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("first.txt", "hello\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        Assert.True((await stack.StageAsync("first.txt")).IsSuccess);

        var diff = await stack.DiffAsync("first.txt", GitDiffSide.Staged);

        Assert.Contains("+hello", diff.Text);
    }

    [Fact]
    public async Task A_deleted_file_shows_its_removed_lines()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("gone.txt", "farewell\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "add");
        File.Delete(Path.Combine(repo.Root, "gone.txt"));
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var diff = await stack.DiffAsync("gone.txt", GitDiffSide.WorkingTree);

        Assert.Contains("-farewell", diff.Text);
    }

    [Fact]
    public async Task A_binary_file_gets_an_explicit_fallback_instead_of_garbage()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await File.WriteAllBytesAsync(Path.Combine(repo.Root, "image.bin"), [0, 1, 2, 3, 0, 255, 254, 0, 0, 1]);
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "bin");
        await File.WriteAllBytesAsync(Path.Combine(repo.Root, "image.bin"), [0, 9, 9, 9, 0, 255, 254, 0, 0, 2]);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var diff = await stack.DiffAsync("image.bin", GitDiffSide.WorkingTree);

        Assert.Equal(GitDiffKind.Binary, diff.Kind);
        Assert.Equal(string.Empty, diff.Text);
    }

    [Fact]
    public async Task An_oversized_diff_is_cut_off_with_a_notice_not_loaded_into_memory()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("big.txt", string.Concat(Enumerable.Repeat("0123456789abcdef\n", 100_000)));
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var diff = await stack.DiffAsync("big.txt", GitDiffSide.WorkingTree);

        Assert.Equal(GitDiffKind.TooLarge, diff.Kind);
        Assert.Equal(string.Empty, diff.Text);
    }

    [Fact]
    public async Task Diffs_never_run_external_diff_tools_or_text_filters()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("t.txt", "one\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "t");
        // A configured external diff driver must be ignored; it would otherwise write this marker file.
        await repo.GitAsync("config", "diff.external", "sh -c 'echo ran > external-ran.flag'");
        repo.Write("t.txt", "two\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var diff = await stack.DiffAsync("t.txt", GitDiffSide.WorkingTree);

        Assert.Contains("+two", diff.Text);
        Assert.False(repo.Exists("external-ran.flag"));
    }

    [Fact]
    public async Task Cancelling_a_git_process_terminates_the_whole_process_tree_before_returning()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var runner = new GitProcessRunner();
        // The alias runs a shell that would create a marker after 3 seconds if it were left running.
        var arguments = new[] { "-c", "alias.hang=!sh -c 'sleep 3; echo late > survived.flag'", "hang" };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        var started = DateTime.UtcNow;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runner.RunAsync(repo.Executable.ExecutablePath, repo.Root, arguments, cancellation.Token));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(3), "cancellation should return promptly");
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.False(repo.Exists("survived.flag"), "a child process outlived cancellation");
    }

    [Fact]
    public async Task A_cancelled_commit_holds_admission_until_git_is_gone_then_blocks_writes_until_refresh()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("x.txt", "x\n");
        await repo.GitAsync("add", ".");
        File.WriteAllText(
            Path.Combine(repo.Root, ".git", "hooks", "pre-commit"),
            "#!/bin/sh\necho started > hook-started.flag\nsleep 5\necho finished > hook-finished.flag\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        using var cancellation = new CancellationTokenSource();
        var snapshot = stack.Sessions.Current!;

        var commit = stack.Commits.CommitAsync(
            new GitGui.Application.Commit.CommitRequest(snapshot.Session.Id, snapshot.Revision, "Slow commit", ""),
            cancellation.Token);
        while (!repo.Exists("hook-started.flag"))
        {
            await Task.Delay(50);
        }

        cancellation.Cancel();
        var outcome = await commit;

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.False(stack.Coordinator.IsBusy);
        Assert.True(stack.Sessions.Current!.IsStale);
        Assert.Equal(OperationStatus.Rejected, (await stack.CommitAsync("again")).Status);

        await Task.Delay(TimeSpan.FromSeconds(6));
        Assert.False(repo.Exists("hook-finished.flag"), "the hook outlived cancellation");
        Assert.Equal("initial", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
        Assert.True((await stack.Sessions.RefreshAsync()).IsSuccess);
        Assert.False(stack.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task Git_runs_without_blocking_on_stdin_or_credential_prompts()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var runner = new GitProcessRunner();

        // `cat` would wait forever on an open stdin; the runner closes it so this returns immediately.
        var arguments = new[] { "-c", "alias.readstdin=!cat", "readstdin" };
        var result = await runner.RunAsync(repo.Executable.ExecutablePath, repo.Root, arguments)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task Failed_git_commands_keep_stderr_as_structured_details()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var result = await repo.TryGitAsync("add", "--", "definitely-missing.txt");

        var exception = Assert.Throws<GitCommandException>(() => result.EnsureSuccess("Unable to stage."));

        Assert.Equal("Unable to stage.", exception.Message);
        Assert.NotEqual(0, exception.ExitCode);
        Assert.Contains("definitely-missing.txt", exception.Details);
    }

    [Fact]
    public async Task Cancelling_from_the_coordinator_stops_a_slow_commit_and_a_time_limit_does_the_same()
    {
        foreach (var useTimeout in new[] { false, true })
        {
            using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
            repo.Write("x.txt", "x\n");
            await repo.GitAsync("add", ".");
            File.WriteAllText(
                Path.Combine(repo.Root, ".git", "hooks", "pre-commit"),
                "#!/bin/sh\necho started > hook-started.flag\nsleep 5\necho finished > hook-finished.flag\n");
            var stack = new RealStack(useTimeout ? TimeSpan.FromSeconds(1.5) : null);
            var snapshot = await stack.OpenAsync(repo.Root);

            var commit = stack.Commits.CommitAsync(
                new GitGui.Application.Commit.CommitRequest(snapshot.Session.Id, snapshot.Revision, "Slow commit", ""));
            if (!useTimeout)
            {
                while (!repo.Exists("hook-started.flag"))
                {
                    await Task.Delay(50);
                }

                Assert.True(stack.Coordinator.CancelActive());
            }

            var outcome = await commit.WaitAsync(TimeSpan.FromSeconds(20));

            Assert.Equal(OperationStatus.Cancelled, outcome.Status);
            Assert.Equal(useTimeout, outcome.Message.Contains("time limit"));
            Assert.False(stack.Coordinator.IsBusy);
            Assert.True(stack.Sessions.Current!.IsStale);
            await Task.Delay(TimeSpan.FromSeconds(5.5));
            Assert.False(repo.Exists("hook-finished.flag"), "the hook outlived the stop");
        }
    }
}
