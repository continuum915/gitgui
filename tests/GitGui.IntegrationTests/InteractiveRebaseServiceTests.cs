using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>
/// <c>GitInteractiveRebaseService</c> reads ranges, previews and runs plans against real Git.
/// One test sets GIT_EDITOR for the process, so this class runs with the other process-environment tests.
/// </summary>
[Collection(ProcessEnvironment.Name)]
public sealed class InteractiveRebaseServiceTests : IDisposable
{
    private static readonly GitProcessRunner Runner = new();
    private readonly GitInteractiveRebaseService _service = new(Runner);
    private readonly GitRebaseService _rebase = new(Runner);
    private readonly GitMergeService _merge = new(Runner);
    private readonly GitRepositoryStatusService _status = new(Runner, new GitStatusParser());
    private readonly List<TempRepo> _repos = [];

    public void Dispose() => _repos.ForEach(repo => repo.Dispose());

    private async Task<TempRepo> RepoAsync()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        return repo;
    }

    private static async Task CommitAsync(TempRepo repo, string path, string content, string message)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", "--", path);
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    /// <summary>"feature" off main with four commits: a.txt, b.txt, c.txt, d.txt, subjects "add a" … "add d".</summary>
    private async Task<TempRepo> FeatureAsync()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "-c", "feature");
        foreach (var name in new[] { "a", "b", "c", "d" })
        {
            await CommitAsync(repo, $"{name}.txt", $"{name}\n", $"add {name}");
        }

        return repo;
    }

    private Task<RebaseRange> RangeAsync(TempRepo repo, string? start = null) => _service.RangeAsync(repo.Root, start, repo.Executable);

    /// <summary>A plan over <paramref name="range"/>: each row is (index into the range's commits, action, message).</summary>
    private static RebasePlan Plan(RebaseRange range, params (int Index, RebaseAction Action, string? Message)[] rows) =>
        new(range.StartId, range.HeadId, rows.Select(row => new RebasePlanStep(range.Commits[row.Index].Id, row.Action, row.Message)).ToList());

    private static (int, RebaseAction, string?) Row(int index, RebaseAction action = RebaseAction.Pick, string? message = null) => (index, action, message);

    private static async Task<string[]> SubjectsAsync(TempRepo repo, string range = "main..HEAD") =>
        (await repo.GitAsync("log", "--format=%s", "--reverse", range)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static async Task<string> MessageAsync(TempRepo repo, string commit) => (await repo.GitAsync("log", "-1", "--format=%B", commit)).TrimEnd('\n');

    private static async Task<string[]> FilesAsync(TempRepo repo, string commit) =>
        (await repo.GitAsync("show", "--format=", "--name-only", commit)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private async Task<GitOperationProgress?> OperationAsync(TempRepo repo) => (await _status.GetStatusAsync(repo.Root, repo.Executable)).Operation;

    private static string[] MessageFolders(TempRepo repo) => Directory.GetDirectories(Path.Combine(repo.Root, ".git"), "gitgui-rebase-*");

    [Fact]
    public async Task The_default_range_is_the_branch_since_it_forked_from_main()
    {
        var repo = await FeatureAsync();

        var range = await RangeAsync(repo);

        Assert.Equal((await repo.GitAsync("rev-parse", "main")).Trim(), range.StartId);
        Assert.Equal(["add a", "add b", "add c", "add d"], range.Commits.Select(commit => commit.Subject));
        Assert.Equal("Since it forked from main", range.DefaultReason);
        Assert.Equal(RebaseRangeLimit.Root, range.Limit);
        Assert.Equal(range.StartId, range.Starts[^1].Id);
        Assert.All(range.Commits, commit => Assert.False(commit.Pushed));
    }

    [Fact]
    public async Task Without_a_fork_point_the_range_is_the_last_ten_and_stops_above_the_root()
    {
        var repo = await RepoAsync();
        for (var i = 1; i <= 12; i++)
        {
            await CommitAsync(repo, "n.txt", $"{i}\n", $"n{i}");
        }

        var range = await RangeAsync(repo);

        Assert.Equal("The last 10 commits", range.DefaultReason);
        Assert.Equal(10, range.Commits.Count);
        Assert.Equal("n3", range.Commits[0].Subject);
        Assert.Equal(12, range.Starts.Count);
        Assert.Equal("initial", range.Starts[^1].Subject);

        var wider = await RangeAsync(repo, range.Starts[^1].Id);
        Assert.Equal(12, wider.Commits.Count);
        Assert.Null(wider.DefaultReason);
    }

    [Fact]
    public async Task A_merge_ends_the_range_and_a_start_behind_it_is_refused()
    {
        var repo = await FeatureAsync();
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "m.txt", "m\n", "on main");
        await repo.GitAsync("switch", "-q", "feature");
        await repo.GitAsync("merge", "-q", "--no-edit", "main");
        await CommitAsync(repo, "e.txt", "e\n", "add e");

        var range = await RangeAsync(repo);

        Assert.Equal(RebaseRangeLimit.Merge, range.Limit);
        Assert.Equal(["add e"], range.Commits.Select(commit => commit.Subject));
        var behind = (await repo.GitAsync("rev-parse", "HEAD~2")).Trim();
        var refused = await Assert.ThrowsAsync<GitCommandException>(() => RangeAsync(repo, behind));
        Assert.True(refused.IsRefusal);
    }

    [Fact]
    public async Task Commits_on_the_upstream_are_marked_pushed_and_counted_in_the_preview()
    {
        var (repo, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.Add(repo);
        _repos.Add(origin);
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "a.txt", "a\n", "add a");
        await CommitAsync(repo, "b.txt", "b\n", "add b");
        await repo.GitAsync("push", "-q", "-u", "origin", "feature");
        await CommitAsync(repo, "c.txt", "c\n", "add c");

        var range = await RangeAsync(repo, (await repo.GitAsync("rev-parse", "main")).Trim());
        var preview = await _service.PreviewAsync(repo.Root, Plan(range, Row(0), Row(1, RebaseAction.Reword, "b!"), Row(2)), repo.Executable);

        Assert.Equal([true, true, false], range.Commits.Select(commit => commit.Pushed));
        Assert.Equal("origin/feature", range.Upstream);
        Assert.Equal(2, preview.Rewritten);
        Assert.Equal(1, preview.Pushed);
    }

    [Fact]
    public async Task A_plan_reorders_drops_rewords_squashes_and_fixes_up()
    {
        var repo = await FeatureAsync();
        var range = await RangeAsync(repo);
        var plan = Plan(range,
            Row(3, RebaseAction.Reword, "D first é \"quoted\"\n\nWith a body"),
            Row(0, RebaseAction.Pick, "A and B together"),
            Row(1, RebaseAction.Squash),
            Row(2, RebaseAction.Drop));

        var result = await _service.RunAsync(repo.Root, plan, autoStash: false, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.Equal(["D first é \"quoted\"", "A and B together"], await SubjectsAsync(repo));
        Assert.Equal("D first é \"quoted\"\n\nWith a body", await MessageAsync(repo, "HEAD~1"));
        Assert.Equal(["a.txt", "b.txt"], await FilesAsync(repo, "HEAD"));
        Assert.False(repo.Exists("c.txt"));
        Assert.Empty(MessageFolders(repo));
    }

    [Fact]
    public async Task A_fixup_keeps_the_message_of_the_row_it_folds_into()
    {
        var repo = await FeatureAsync();
        var range = await RangeAsync(repo);

        await _service.RunAsync(repo.Root, Plan(range, Row(0), Row(1), Row(2), Row(3, RebaseAction.Fixup)), autoStash: false, repo.Executable);

        Assert.Equal(["add a", "add b", "add c"], await SubjectsAsync(repo));
        Assert.Equal(["c.txt", "d.txt"], await FilesAsync(repo, "HEAD"));
    }

    [Fact]
    public async Task An_edit_stop_adds_staged_changes_to_that_commit_on_continue_and_keeps_its_message()
    {
        var repo = await FeatureAsync();
        var range = await RangeAsync(repo);

        var stopped = await _service.RunAsync(repo.Root, Plan(range, Row(0), Row(1, RebaseAction.Edit), Row(2), Row(3)), autoStash: false, repo.Executable);
        var operation = await OperationAsync(repo);

        Assert.Equal(RebaseOutcome.EditStopped, stopped.Outcome);
        Assert.Equal((2, 4), (stopped.Step, stopped.Total));
        Assert.True(operation!.StoppedToEdit);
        Assert.Equal(RebaseAction.Edit, operation.CurrentAction);
        Assert.Equal((2, 4), (operation.Step, operation.Total));
        Assert.Single(MessageFolders(repo));

        repo.Write("b2.txt", "more\n");
        await repo.GitAsync("add", "b2.txt");
        var finished = await _rebase.ContinueAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, finished.Outcome);
        Assert.Equal(["add a", "add b", "add c", "add d"], await SubjectsAsync(repo));
        Assert.Equal(["b.txt", "b2.txt"], await FilesAsync(repo, "HEAD~2"));
        Assert.Empty(MessageFolders(repo));
    }

    [Fact]
    public async Task A_conflict_is_predicted_and_continue_keeps_the_plans_message()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "f.txt", "1\n", "create f");
        await CommitAsync(repo, "f.txt", "2\n", "change f");
        var range = await RangeAsync(repo);
        var plan = Plan(range, Row(0, RebaseAction.Drop), Row(1, RebaseAction.Reword, "Change f, reworded"));

        var preview = await _service.PreviewAsync(repo.Root, plan, repo.Executable);
        var stopped = await _service.RunAsync(repo.Root, plan, autoStash: false, repo.Executable);

        Assert.Equal(2, preview.StopsAt!.Step);
        Assert.Equal(["f.txt"], preview.StopsAt.Paths);
        Assert.Equal(RebaseOutcome.Stopped, stopped.Outcome);
        Assert.Equal(["f.txt"], stopped.ConflictPaths);
        Assert.Equal(RebaseAction.Reword, (await OperationAsync(repo))!.CurrentAction);

        repo.Write("f.txt", "2\n");
        await repo.GitAsync("add", "f.txt");
        var finished = await _rebase.ContinueAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, finished.Outcome);
        Assert.Equal(["Change f, reworded"], await SubjectsAsync(repo));
    }

    [Fact]
    public async Task Abort_returns_the_branch_and_the_next_read_removes_the_message_folder()
    {
        var repo = await FeatureAsync();
        var head = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        var range = await RangeAsync(repo);
        await _service.RunAsync(repo.Root, Plan(range, Row(0, RebaseAction.Edit), Row(1, RebaseAction.Reword, "x"), Row(2), Row(3)), autoStash: false, repo.Executable);

        await _merge.AbortAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);
        Assert.Single(MessageFolders(repo));
        await RangeAsync(repo);

        Assert.Equal(head, (await repo.GitAsync("rev-parse", "HEAD")).Trim());
        Assert.Empty(MessageFolders(repo));
    }

    [Fact]
    public async Task Skip_at_a_conflict_leaves_the_commit_out()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "f.txt", "1\n", "create f");
        await CommitAsync(repo, "f.txt", "2\n", "change f");
        await CommitAsync(repo, "g.txt", "g\n", "add g");
        var range = await RangeAsync(repo);

        var stopped = await _service.RunAsync(repo.Root, Plan(range, Row(1, RebaseAction.Reword, "lost with its commit"), Row(0), Row(2)), autoStash: false, repo.Executable);
        var skipped = await _rebase.SkipAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);

        Assert.Equal((RebaseOutcome.Stopped, 1, 3), (stopped.Outcome, stopped.Step, stopped.Total));
        Assert.Equal(RebaseOutcome.Replayed, skipped.Outcome);
        Assert.Equal(["create f", "add g"], await SubjectsAsync(repo));
        Assert.Empty(MessageFolders(repo));
    }

    [Fact]
    public async Task Uncommitted_changes_are_stashed_and_restored_with_autostash()
    {
        var repo = await FeatureAsync();
        repo.Write("README.md", "dirty\n");
        var range = await RangeAsync(repo);

        var result = await _service.RunAsync(repo.Root, Plan(range, Row(0), Row(1, RebaseAction.Drop), Row(2), Row(3)), autoStash: true, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.Equal("dirty\n", repo.Read("README.md"));
        Assert.Equal(["add a", "add c", "add d"], await SubjectsAsync(repo));
    }

    [Fact]
    public async Task A_moved_branch_is_refused_and_nothing_changes()
    {
        var repo = await FeatureAsync();
        var range = await RangeAsync(repo);
        await CommitAsync(repo, "e.txt", "e\n", "add e");

        var refused = await Assert.ThrowsAsync<GitCommandException>(() =>
            _service.RunAsync(repo.Root, Plan(range, Row(0, RebaseAction.Drop), Row(1), Row(2), Row(3)), autoStash: false, repo.Executable));

        Assert.True(refused.IsRefusal);
        Assert.Equal(5, (await SubjectsAsync(repo)).Length);
    }

    [Fact]
    public async Task A_linked_worktree_whose_path_has_spaces_and_a_quote_runs_a_plan()
    {
        var repo = await FeatureAsync();
        var linked = Path.Combine(Path.GetTempPath(), $"gitgui it's {Guid.NewGuid():N}");
        await repo.GitAsync("worktree", "add", "-q", "-b", "other", linked, "feature");
        try
        {
            var range = await _service.RangeAsync(linked, null, repo.Executable);
            var plan = Plan(range, Row(0, RebaseAction.Reword, "Reworded in the linked worktree"), Row(1), Row(2), Row(3));

            var result = await _service.RunAsync(linked, plan, autoStash: false, repo.Executable);

            Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
            Assert.Equal(["Reworded in the linked worktree", "add b", "add c", "add d"], await SubjectsAsync(repo, "main..other"));
        }
        finally
        {
            await repo.TryGitAsync("worktree", "remove", "--force", linked);
        }
    }

    [Fact]
    public async Task Hostile_config_hooks_and_editors_do_not_change_the_plan()
    {
        var repo = await FeatureAsync();
        foreach (var (key, value) in new[]
                 {
                     ("rebase.abbreviateCommands", "true"), ("rebase.instructionFormat", "%an %s"), ("rebase.missingCommitsCheck", "error"),
                     ("core.commentChar", ";"), ("rebase.autoSquash", "true"), ("rebase.updateRefs", "true"),
                     ("core.editor", "false"), ("sequence.editor", "false"), ("commit.cleanup", "strip")
                 })
        {
            await repo.GitAsync("config", key, value);
        }

        repo.Write(".git/hooks/commit-msg", "#!/bin/sh\nexit 1\n");
        var range = await RangeAsync(repo);
        Environment.SetEnvironmentVariable("GIT_EDITOR", "false");
        try
        {
            var plan = Plan(range, Row(0, RebaseAction.Reword, "#12 keeps its hash"), Row(1, RebaseAction.Drop), Row(2, RebaseAction.Pick, "C and D"), Row(3, RebaseAction.Squash));

            var result = await _service.RunAsync(repo.Root, plan, autoStash: false, repo.Executable);

            Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
            Assert.Equal(["#12 keeps its hash", "C and D"], await SubjectsAsync(repo));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_EDITOR", null);
        }
    }

    [Fact]
    public async Task Old_git_gets_no_conflict_preview()
    {
        var repo = await FeatureAsync();
        var range = await RangeAsync(repo);

        var preview = await _service.PreviewAsync(repo.Root, Plan(range, Row(1), Row(0), Row(2), Row(3)), repo.Executable with { Version = "2.39.0" });

        Assert.Equal("No conflict preview with Git 2.39.0 (needs 2.40)", preview.UnknownReason);
        Assert.Equal(4, preview.Rewritten);
    }
}

/// <summary>Interactive rebase: the workflow over the real stack, so the editor's reads and the stale check agree with real status.</summary>
public sealed class InteractiveRebaseWorkflowTests : IDisposable
{
    private readonly List<TempRepo> _repos = [];

    public void Dispose() => _repos.ForEach(repo => repo.Dispose());

    [Fact]
    public async Task The_workflow_reads_the_range_and_files_and_runs_a_plan_against_the_real_status()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        await repo.GitAsync("switch", "-q", "-c", "feature");
        foreach (var name in new[] { "a", "b" })
        {
            repo.Write($"{name}.txt", $"{name}\n");
            await repo.GitAsync("add", "--", $"{name}.txt");
            await repo.GitAsync("commit", "-q", "-m", $"add {name}");
        }

        var stack = new RealStack();
        var snapshot = (await stack.Sessions.OpenAsync(repo.Root)).Snapshot!;
        var range = (await stack.EditCommits.RangeAsync(null)).Value!;
        var files = (await stack.EditCommits.FilesAsync(range.Commits[0].Id)).Value!;
        var plan = new RebasePlan(range.StartId, range.HeadId,
            [new RebasePlanStep(range.Commits[0].Id, RebaseAction.Reword, "A, reworded"), new RebasePlanStep(range.Commits[1].Id, RebaseAction.Squash)]);
        var run = await stack.EditCommits.RunAsync(new GitGui.Application.Rebase.RebasePlanIntent(snapshot.Session.Id, snapshot.Revision, plan, false, "feature"));

        Assert.Equal(["a.txt"], files.Select(file => file.Path));
        Assert.True(run.Outcome.IsSuccess, run.Outcome.Message);
        Assert.Equal("Rewrote feature · 2 commits → 1", run.Outcome.Message);
        Assert.Equal("A, reworded", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
    }
}
