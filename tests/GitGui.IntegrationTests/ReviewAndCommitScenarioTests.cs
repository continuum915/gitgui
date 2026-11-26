using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>The M1 acceptance scenarios, run through the real application stack against real Git.</summary>
public sealed class ReviewAndCommitScenarioTests
{
    [Fact]
    public async Task Opening_a_nested_folder_resolves_the_worktree_root_and_reads_status()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("src/deep/file.txt", "one\n");
        var stack = new RealStack();

        var snapshot = await stack.OpenAsync(Path.Combine(repo.Root, "src", "deep"));

        Assert.Equal(Path.GetFileName(repo.Root), Path.GetFileName(snapshot.Session.Root));
        Assert.Equal("main", snapshot.Status.Branch.Head);
        Assert.Contains(snapshot.Status.Files, file => file.Path == "src/deep/file.txt" && file.IsUntracked);
    }

    [Fact]
    public async Task Staging_and_unstaging_a_tracked_modification_changes_only_that_file()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("a.txt", "a1\n");
        repo.Write("b.txt", "b1\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "files");
        repo.Write("a.txt", "a2\n");
        repo.Write("b.txt", "b2\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var staged = await stack.StageAsync("a.txt");

        Assert.True(staged.IsSuccess, staged.Message);
        Assert.Equal("a.txt", (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());
        Assert.Equal("b.txt", (await repo.GitAsync("diff", "--name-only")).Trim());

        var unstaged = await stack.UnstageAsync("a.txt");

        Assert.True(unstaged.IsSuccess, unstaged.Message);
        Assert.Equal(string.Empty, (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());
        Assert.Equal("a2\n", repo.Read("a.txt"));
    }

    [Fact]
    public async Task First_commit_scenario_stage_unstage_and_commit_without_any_prior_head()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("first.txt", "hello\n");
        var stack = new RealStack();
        var opened = await stack.OpenAsync(repo.Root);
        Assert.True(opened.Status.Branch.IsUnborn);

        Assert.True((await stack.StageAsync("first.txt")).IsSuccess);
        Assert.Contains("A  first.txt", await repo.GitAsync("status", "--short"));

        var unstaged = await stack.UnstageAsync("first.txt");

        Assert.True(unstaged.IsSuccess, unstaged.Message);
        Assert.Contains("?? first.txt", await repo.GitAsync("status", "--short"));
        Assert.Equal("hello\n", repo.Read("first.txt"));

        Assert.True((await stack.StageAsync("first.txt")).IsSuccess);
        var committed = await stack.CommitAsync("Add first file", "The very first commit.");

        Assert.True(committed.IsSuccess, committed.Message);
        Assert.Equal("Add first file", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
        Assert.Equal("The very first commit.", (await repo.GitAsync("log", "-1", "--format=%b")).Trim());
        Assert.False(stack.Sessions.Current!.Status.Branch.IsUnborn);
        Assert.Empty(stack.Sessions.Current.Status.Files);
    }

    [Fact]
    public async Task Partial_staging_commits_version_A_and_keeps_version_B_unstaged()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("doc.txt", "base\n");
        await repo.GitAsync("add", "doc.txt");
        await repo.GitAsync("commit", "-q", "-m", "base");

        repo.Write("doc.txt", "version A\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        Assert.True((await stack.StageAsync("doc.txt")).IsSuccess);
        repo.Write("doc.txt", "version B\n");
        await stack.Sessions.RefreshAsync();

        var file = Assert.Single(stack.Sessions.Current!.Status.Files);
        Assert.True(file.HasStagedChange && file.HasWorkingTreeChange);

        var staged = await stack.DiffAsync("doc.txt", GitDiffSide.Staged);
        var working = await stack.DiffAsync("doc.txt", GitDiffSide.WorkingTree);
        Assert.Contains("+version A", staged.Text);
        Assert.DoesNotContain("version B", staged.Text);
        Assert.Contains("-version A", working.Text);
        Assert.Contains("+version B", working.Text);

        var committed = await stack.CommitAsync("Commit version A");

        Assert.True(committed.IsSuccess, committed.Message);
        Assert.Equal("version A\n", await repo.GitAsync("show", "HEAD:doc.txt"));
        var remaining = Assert.Single(stack.Sessions.Current!.Status.Files);
        Assert.True(remaining.HasWorkingTreeChange && !remaining.HasStagedChange);
        Assert.Equal("version B\n", repo.Read("doc.txt"));
    }

    [Theory]
    [InlineData("with space.txt")]
    [InlineData("ünïcode-日本語.txt")]
    [InlineData("-leading-dash.txt")]
    [InlineData("[ab].txt")]
    [InlineData("100%.txt")]
    [InlineData("#hash and 'quote'.txt")]
    [InlineData("nested dir/sub folder/file.txt")]
    public async Task Unusual_file_names_round_trip_through_stage_and_unstage(string name)
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write(name, "content\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var listed = stack.Sessions.Current!.Status.Files.Single(file => file.IsUntracked).Path;

        var staged = await stack.StageAsync(listed);
        Assert.True(staged.IsSuccess, staged.Message);
        var stagedFile = Assert.Single(stack.Sessions.Current!.Status.Files);
        Assert.True(stagedFile.HasStagedChange);

        var unstaged = await stack.UnstageAsync(stagedFile.Path);
        Assert.True(unstaged.IsSuccess, unstaged.Message);
        Assert.True(Assert.Single(stack.Sessions.Current!.Status.Files).IsUntracked);
        Assert.Equal("content\n", repo.Read(name));
    }

    [Fact]
    public async Task A_path_that_looks_like_a_pattern_stages_only_that_exact_file()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("a.txt", "a\n");
        repo.Write("b.txt", "b\n");
        repo.Write("[ab].txt", "literal\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await stack.StageAsync("[ab].txt");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("[ab].txt", (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());
        Assert.Contains("?? a.txt", await repo.GitAsync("status", "--short"));
        Assert.Contains("?? b.txt", await repo.GitAsync("status", "--short"));
    }

    [Fact]
    public async Task Bulk_actions_with_very_many_long_paths_are_batched_and_complete()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        // ~800 paths of ~70 characters comfortably exceed a single Windows command line.
        var names = Enumerable.Range(0, 800).Select(i => $"generated-folder-with-a-long-name/file-with-a-fairly-long-name-{i:D4}.txt").ToArray();
        foreach (var name in names)
        {
            repo.Write(name, $"{name}\n");
        }

        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var staged = await stack.StageAsync(names);

        Assert.True(staged.IsSuccess, staged.Message);
        Assert.Equal(800, (await repo.GitAsync("diff", "--cached", "--name-only")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);

        var unstaged = await stack.UnstageAsync(names);

        Assert.True(unstaged.IsSuccess, unstaged.Message);
        Assert.Equal(string.Empty, (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());
    }

    [Fact]
    public async Task Deleted_files_stage_and_unstage_without_touching_other_files()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("gone.txt", "bye\n");
        repo.Write("stays.txt", "hi\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "files");
        File.Delete(Path.Combine(repo.Root, "gone.txt"));
        repo.Write("stays.txt", "hi there\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.True((await stack.StageAsync("gone.txt")).IsSuccess);
        Assert.Equal("gone.txt", (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());

        Assert.True((await stack.UnstageAsync("gone.txt")).IsSuccess);
        Assert.Equal(string.Empty, (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());
        Assert.False(repo.Exists("gone.txt"));
        Assert.Equal("hi there\n", repo.Read("stays.txt"));
    }

    [Fact]
    public async Task A_staged_rename_is_listed_with_its_origin_and_unstaging_restores_both_paths()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("old name.txt", "some long enough content to be detected as a rename\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "add");
        await repo.GitAsync("mv", "old name.txt", "new name.txt");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var rename = Assert.Single(stack.Sessions.Current!.Status.Files);
        Assert.Equal("new name.txt", rename.Path);
        Assert.Equal("old name.txt", rename.OriginalPath);

        var unstaged = await stack.UnstageAsync("new name.txt");

        Assert.True(unstaged.IsSuccess, unstaged.Message);
        var status = (await repo.GitAsync("status", "--short")).Replace("\"", "");
        Assert.DoesNotContain("R ", status);
        Assert.Contains("?? new name.txt", status);
        Assert.Contains(" D old name.txt", status);
    }

    [Fact]
    public async Task Mixed_changes_operate_only_on_the_intended_entries()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("keep.txt", "k\n");
        repo.Write("edit.txt", "e\n");
        repo.Write("remove.txt", "r\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "files");
        repo.Write("edit.txt", "e2\n");
        File.Delete(Path.Combine(repo.Root, "remove.txt"));
        repo.Write("added.txt", "new\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        Assert.True((await stack.StageAsync("edit.txt", "added.txt")).IsSuccess);

        var status = (await repo.GitAsync("status", "--short")).Replace("\"", "");
        Assert.Contains("M  edit.txt", status);
        Assert.Contains("A  added.txt", status);
        Assert.Contains(" D remove.txt", status);
        Assert.DoesNotContain("keep.txt", status);
    }

    [Fact]
    public async Task A_rejecting_pre_commit_hook_keeps_the_index_and_reports_the_hook_output()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("hooks-dir-test.txt", "x\n");
        await repo.GitAsync("add", ".");
        var hook = Path.Combine(repo.Root, ".git", "hooks", "pre-commit");
        File.WriteAllText(hook, "#!/bin/sh\necho 'lint failed: please fix' >&2\nexit 1\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await stack.CommitAsync("Should not land");

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.False(outcome.WriteCompleted);
        Assert.Contains("lint failed: please fix", outcome.Details);
        Assert.Contains("A  hooks-dir-test.txt", await repo.GitAsync("status", "--short"));
        Assert.Equal("initial", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
        Assert.False(stack.Coordinator.IsBusy);
    }

    [Fact]
    public async Task A_missing_identity_is_explained_before_any_commit_is_attempted()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("x.txt", "x\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("config", "--unset", "user.name");
        await repo.GitAsync("config", "--unset", "user.email");
        await repo.GitAsync("config", "user.useConfigOnly", "true");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var previous = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");
        var previousSystem = Environment.GetEnvironmentVariable("GIT_CONFIG_NOSYSTEM");
        try
        {
            // Hide the machine's own identity so the scenario is deterministic.
            Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", Path.Combine(repo.Root, "no-such-global-config"));
            Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");

            var outcome = await stack.CommitAsync("Needs identity");

            Assert.Equal(OperationStatus.Rejected, outcome.Status);
            Assert.Contains("user.name", outcome.Message);
            Assert.Equal("initial", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", previous);
            Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", previousSystem);
        }
    }

    [Fact]
    public async Task Changes_made_by_a_terminal_after_review_are_detected_before_staging()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("a.txt", "a\n");
        repo.Write("b.txt", "b\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        await repo.GitAsync("add", "b.txt"); // another tool changes the index behind the app's back
        var outcome = await stack.StageAsync("a.txt");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("outside the app", outcome.Message);
        Assert.DoesNotContain("A  a.txt", await repo.GitAsync("status", "--short"));
        Assert.Contains(stack.Sessions.Current!.Status.Files, file => file.Path == "b.txt" && file.HasStagedChange);
    }

    [Fact]
    public async Task A_merge_in_progress_with_conflicts_is_detected_and_blocks_commit()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("c.txt", "base\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "base");
        await repo.GitAsync("checkout", "-q", "-b", "other");
        repo.Write("c.txt", "other side\n");
        await repo.GitAsync("commit", "-q", "-am", "other");
        await repo.GitAsync("checkout", "-q", "main");
        repo.Write("c.txt", "main side\n");
        await repo.GitAsync("commit", "-q", "-am", "main");
        var merge = await repo.TryGitAsync("merge", "other");
        Assert.NotEqual(0, merge.ExitCode);
        var stack = new RealStack();

        var snapshot = await stack.OpenAsync(repo.Root);

        Assert.True(snapshot.Status.HasConflicts);
        Assert.Equal(GitOperationKind.Merge, snapshot.Status.InProgressOperation);
        var conflict = Assert.Single(snapshot.Status.Files);
        Assert.True(conflict.IsUnmerged);

        var commit = await stack.CommitAsync("Try anyway");
        Assert.Equal(OperationStatus.Rejected, commit.Status);

        var stage = await stack.StageAsync("c.txt");
        Assert.Equal(OperationStatus.Rejected, stage.Status);
        Assert.Contains("merge conflicts", stage.Message);
    }

    [Fact]
    public async Task A_paused_cherry_pick_is_detected()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("c.txt", "base\n");
        await repo.GitAsync("add", ".");
        await repo.GitAsync("commit", "-q", "-m", "base");
        await repo.GitAsync("checkout", "-q", "-b", "other");
        repo.Write("c.txt", "other\n");
        await repo.GitAsync("commit", "-q", "-am", "other");
        var pick = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        await repo.GitAsync("checkout", "-q", "main");
        repo.Write("c.txt", "main\n");
        await repo.GitAsync("commit", "-q", "-am", "main");
        await repo.TryGitAsync("cherry-pick", pick);

        var snapshot = await new RealStack().OpenAsync(repo.Root);

        Assert.Equal(GitOperationKind.CherryPick, snapshot.Status.InProgressOperation);
    }

    [Fact]
    public async Task A_clean_repository_reports_no_operation_and_no_changes()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);

        var snapshot = await new RealStack().OpenAsync(repo.Root);

        Assert.Equal(GitOperationKind.None, snapshot.Status.InProgressOperation);
        Assert.Empty(snapshot.Status.Files);
        Assert.False(snapshot.Status.Branch.IsUnborn);
    }
}
