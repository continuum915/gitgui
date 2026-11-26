using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary><c>GitRebaseService</c> previews, rebases, continues and skips against real Git. Some tests set
/// GIT_EDITOR for the process, so this class runs alone.</summary>
[Collection(ProcessEnvironment.Name)]
public sealed class RebaseServiceTests : IDisposable
{
    private const string Main = "refs/heads/main";
    private static readonly GitProcessRunner Runner = new();
    private readonly GitRebaseService _service = new(Runner);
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

    /// <summary>
    /// "feature" has three commits (a, README, b) and is checked out; main changed README.md, so with
    /// <paramref name="conflict"/> the replay stops at commit 2 of 3. Main also has a.txt's commit cherry-picked when
    /// <paramref name="dropped"/>.
    /// </summary>
    private async Task<TempRepo> DivergedAsync(bool conflict = true, bool dropped = false)
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "a.txt", "a\n", "feature a");
        await CommitAsync(repo, conflict ? "README.md" : "r.txt", "feature side\n", "feature readme");
        await CommitAsync(repo, "b.txt", "b\n", "feature b");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "README.md", "main side\n", "main readme");
        if (dropped)
        {
            await repo.GitAsync("cherry-pick", "feature~2");
        }

        await repo.GitAsync("switch", "-q", "feature");
        return repo;
    }

    private Task<RebasePreview> PreviewAsync(TempRepo repo, GitExecutableInfo? executable = null) =>
        _service.PreviewAsync(repo.Root, Main, executable ?? repo.Executable);

    private Task<RebaseResult> RebaseAsync(TempRepo repo, bool autoStash = false) =>
        _service.RebaseAsync(repo.Root, new RebaseRequest(Main, autoStash), repo.Executable);

    private static async Task<string> RevAsync(TempRepo repo, string name) => (await repo.GitAsync("rev-parse", name)).Trim();

    private static async Task<string[]> SubjectsAsync(TempRepo repo, string range) =>
        (await repo.GitAsync("log", "--format=%s", "--reverse", range)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private async Task<GitOperationProgress?> OperationAsync(TempRepo repo) => (await _status.GetStatusAsync(repo.Root, repo.Executable)).Operation;

    private static async Task<IReadOnlyList<string>> AllRefsAsync(TempRepo repo) =>
        (await repo.GitAsync("for-each-ref", "--format=%(refname) %(objectname)")).Split('\n');

    [Fact]
    public async Task A_branch_already_containing_onto_previews_as_up_to_date()
    {
        var repo = await DivergedAsync();
        await repo.GitAsync("merge", "-q", "--no-edit", "-X", "ours", "main");

        var preview = await PreviewAsync(repo);

        Assert.Equal(RebasePreviewKind.UpToDate, preview.Kind);
        Assert.Equal(await RevAsync(repo, "HEAD"), preview.Heads.HeadId);
        Assert.Equal("main", preview.OntoArgument);
    }

    [Fact]
    public async Task A_branch_behind_onto_previews_and_rebases_as_a_fast_forward()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "m1.txt", "1\n", "main one");
        await CommitAsync(repo, "m2.txt", "2\n", "main two");
        await repo.GitAsync("switch", "-q", "feature");

        var preview = await PreviewAsync(repo);
        var result = await RebaseAsync(repo);

        Assert.Equal((RebasePreviewKind.FastForward, 2), (preview.Kind, preview.FastForwardCount));
        Assert.Equal(RebaseOutcome.FastForwarded, result.Outcome);
        Assert.Equal(await RevAsync(repo, "main"), await RevAsync(repo, "HEAD"));
    }

    [Fact]
    public async Task A_clean_replay_lists_its_commits_counts_dropped_and_flattened_and_moves_no_ref()
    {
        var repo = await DivergedAsync(conflict: false, dropped: true);
        await repo.GitAsync("switch", "-q", "-c", "side", "feature~1");
        await CommitAsync(repo, "side.txt", "s\n", "side work");
        await repo.GitAsync("switch", "-q", "feature");
        await repo.GitAsync("merge", "-q", "--no-ff", "--no-edit", "side");
        var refs = await AllRefsAsync(repo);

        var preview = await PreviewAsync(repo);

        Assert.Equal(RebasePreviewKind.Replay, preview.Kind);
        Assert.Equal(["feature b", "feature readme", "side work"], preview.Commits.Select(commit => commit.Subject).Order());
        Assert.Equal((1, 1), (preview.Dropped, preview.Flattened));
        Assert.Null(preview.StopsAt);
        Assert.Equal(refs, await AllRefsAsync(repo));
        Assert.Empty((await repo.GitAsync("status", "--porcelain")).Trim());
    }

    [Fact]
    public async Task The_simulated_stop_agrees_with_the_real_rebase()
    {
        var repo = await DivergedAsync();

        var preview = await PreviewAsync(repo);
        var result = await RebaseAsync(repo);

        Assert.Equal(RebasePreviewKind.Conflicts, preview.Kind);
        Assert.Equal((2, "feature readme"), (preview.StopsAt!.Step, preview.StopsAt.Commit.Subject));
        Assert.Equal(RebaseOutcome.Stopped, result.Outcome);
        Assert.Equal((preview.StopsAt.Step, preview.Commits.Count), (result.Step, result.Total));
        Assert.Equal(preview.StopsAt.Paths, result.ConflictPaths);
        var operation = (await OperationAsync(repo))!;
        Assert.Equal((preview.StopsAt.Commit.Id, "feature readme"), (operation.CurrentCommitId, operation.CurrentSubject));
    }

    [Fact]
    public async Task Old_git_and_long_branches_get_no_conflict_preview_but_keep_the_list()
    {
        var repo = await DivergedAsync();

        var old = await PreviewAsync(repo, repo.Executable with { Version = "2.39.1" });

        Assert.Equal(RebasePreviewKind.Unknown, old.Kind);
        Assert.Equal("No conflict preview with Git 2.39.1 (needs 2.40)", old.UnknownReason);
        Assert.Equal(3, old.Commits.Count);

        for (var index = 0; index < GitRebaseSupport.ConflictPreviewLimit - 2; index++)
        {
            await repo.GitAsync("commit", "-q", "--allow-empty", "-m", $"empty {index}");
        }

        var tooMany = await PreviewAsync(repo);
        Assert.Equal(RebasePreviewKind.Unknown, tooMany.Kind);
        Assert.Equal("No conflict preview for more than 100 commits", tooMany.UnknownReason);
    }

    [Fact]
    public async Task Pushed_commits_are_counted_against_the_upstream()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.AddRange([local, origin]);
        await local.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(local, "a.txt", "a\n", "pushed");
        await local.GitAsync("push", "-q", "-u", "origin", "feature");
        await CommitAsync(local, "b.txt", "b\n", "local only");
        await local.GitAsync("switch", "-q", "main");
        await CommitAsync(local, "m.txt", "m\n", "main work");
        await local.GitAsync("switch", "-q", "feature");

        var preview = await PreviewAsync(local);
        var result = await RebaseAsync(local);

        Assert.Equal(("origin/feature", 1), (preview.Upstream, preview.Pushed));
        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.True(result.RewroteUpstreamCommits);
        Assert.Equal(2, result.Total);
    }

    [Fact]
    public async Task Config_cannot_change_what_runs()
    {
        var repo = await DivergedAsync(conflict: false);
        foreach (var (key, value) in new[] { ("rebase.rebaseMerges", "true"), ("rebase.updateRefs", "true"), ("rebase.autoSquash", "true"), ("rebase.backend", "apply"), ("rebase.autoStash", "true") })
        {
            await repo.GitAsync("config", key, value);
        }

        await repo.GitAsync("branch", "pointer", "feature~1");
        await repo.GitAsync("commit", "-q", "--allow-empty", "-m", "fixup! feature a");

        var result = await RebaseAsync(repo);

        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.Equal(["initial", "main readme", "feature a", "feature readme", "feature b", "fixup! feature a"], await SubjectsAsync(repo, "HEAD"));
        Assert.Equal(await RevAsync(repo, "pointer"), await RevAsync(repo, "ORIG_HEAD~2"));
    }

    [Fact]
    public async Task Uncommitted_changes_are_refused_without_autostash_and_carried_with_it()
    {
        var repo = await DivergedAsync(conflict: false);
        repo.Write("a.txt", "my edit\n");
        var head = await RevAsync(repo, "HEAD");

        var refused = await Assert.ThrowsAsync<GitCommandException>(() => RebaseAsync(repo));
        Assert.True(refused.IsRefusal);
        Assert.Equal(head, await RevAsync(repo, "HEAD"));

        var result = await RebaseAsync(repo, autoStash: true);
        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.Equal("my edit\n", repo.Read("a.txt"));
        Assert.False(result.AutostashConflicted);
    }

    [Fact]
    public async Task Stop_then_continue_with_a_user_editor_that_fails_then_finish()
    {
        var repo = await DivergedAsync();
        await repo.GitAsync("config", "core.editor", "false");
        Environment.SetEnvironmentVariable("GIT_EDITOR", "false");
        try
        {
            await RebaseAsync(repo);
            var refused = await Assert.ThrowsAsync<GitCommandException>(() => _service.ContinueAsync(repo.Root, GitOperationKind.Rebase, repo.Executable));
            Assert.True(refused.IsRefusal);

            repo.Write("README.md", "resolved\n");
            await repo.GitAsync("add", "README.md");
            var result = await _service.ContinueAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);

            Assert.Equal((RebaseOutcome.Replayed, 3), (result.Outcome, result.Total));
            Assert.Equal(["feature a", "feature readme", "feature b"], await SubjectsAsync(repo, "main..HEAD"));
            Assert.Null(await OperationAsync(repo));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_EDITOR", null);
        }
    }

    [Fact]
    public async Task Continue_stops_again_at_the_next_conflict()
    {
        var repo = await DivergedAsync();
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "b.txt", "main b\n", "main b");
        await repo.GitAsync("switch", "-q", "feature");
        await RebaseAsync(repo);
        repo.Write("README.md", "resolved\n");
        await repo.GitAsync("add", "README.md");

        var result = await _service.ContinueAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);

        Assert.Equal((RebaseOutcome.Stopped, 3, 3), (result.Outcome, result.Step, result.Total));
        Assert.Equal("b.txt", Assert.Single(result.ConflictPaths));
    }

    [Fact]
    public async Task A_commit_made_empty_by_its_resolution_is_dropped()
    {
        var repo = await DivergedAsync();
        await RebaseAsync(repo);
        await repo.GitAsync("checkout", "--ours", "README.md");
        await repo.GitAsync("add", "README.md");

        var result = await _service.ContinueAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.Equal(["feature a", "feature b"], await SubjectsAsync(repo, "main..HEAD"));
    }

    [Fact]
    public async Task Skip_leaves_the_commit_out()
    {
        var repo = await DivergedAsync();
        await RebaseAsync(repo);

        var result = await _service.SkipAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.Equal(["feature a", "feature b"], await SubjectsAsync(repo, "main..HEAD"));
        Assert.Equal("main side\n", repo.Read("README.md"));
    }

    [Fact]
    public async Task An_autostash_that_conflicts_on_restore_is_kept()
    {
        var repo = await DivergedAsync(conflict: false);
        repo.Write("README.md", "my edit\n");

        var result = await RebaseAsync(repo, autoStash: true);

        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.True(result.AutostashConflicted);
        Assert.Single((await repo.GitAsync("stash", "list")).Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData(GitOperationKind.CherryPick)]
    [InlineData(GitOperationKind.Revert)]
    public async Task Cherry_pick_and_revert_continue_keeping_the_message(GitOperationKind kind)
    {
        var repo = await DivergedAsync();
        Environment.SetEnvironmentVariable("GIT_EDITOR", "false");
        try
        {
            await StartAsync(repo, kind);
            var operation = (await OperationAsync(repo))!;
            Assert.Equal(kind, operation.Kind);
            Assert.NotNull(operation.CurrentSubject);

            repo.Write("README.md", "resolved\n");
            await repo.GitAsync("add", "README.md");
            var result = await _service.ContinueAsync(repo.Root, kind, repo.Executable);

            Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
            var subject = (await repo.GitAsync("log", "-1", "--format=%s")).Trim();
            Assert.Equal(kind == GitOperationKind.CherryPick ? "feature readme" : "Revert \"main readme\"", subject);
            Assert.Null(await OperationAsync(repo));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_EDITOR", null);
        }
    }

    [Theory]
    [InlineData(GitOperationKind.CherryPick)]
    [InlineData(GitOperationKind.Revert)]
    public async Task Cherry_pick_and_revert_skip(GitOperationKind kind)
    {
        var repo = await DivergedAsync();
        await StartAsync(repo, kind);
        var head = await RevAsync(repo, "HEAD");

        var result = await _service.SkipAsync(repo.Root, kind, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, result.Outcome);
        Assert.Equal(head, await RevAsync(repo, "HEAD"));
        Assert.Null(await OperationAsync(repo));
    }

    /// <summary>Main (README "main side") cherry-picks feature's README commit, or reverts a later README commit; both conflict.</summary>
    private static async Task StartAsync(TempRepo repo, GitOperationKind kind)
    {
        await repo.GitAsync("switch", "-q", "main");
        if (kind == GitOperationKind.CherryPick)
        {
            await repo.TryGitAsync("cherry-pick", "feature~1");
            return;
        }

        var revert = await RevAsync(repo, "HEAD");
        await CommitAsync(repo, "README.md", "main again\n", "main readme again");
        await repo.TryGitAsync("revert", "--no-edit", revert);
    }
}

/// <summary>Tests that change the process environment run alone, so other tests never see it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironment
{
    public const string Name = "Process environment";
}
