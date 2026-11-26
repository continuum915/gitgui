using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary><c>GitCommitActionService</c> lists, previews, cherry-picks and reverts against real Git.</summary>
public sealed class CommitActionServiceTests : IDisposable
{
    private const string Feature = "refs/heads/feature";
    private static readonly GitProcessRunner Runner = new();
    private readonly GitCommitActionService _service = new(Runner);
    private readonly GitRebaseService _steps = new(Runner);
    private readonly GitRepositoryStatusService _status = new(Runner, new GitStatusParser());
    private readonly List<TempRepo> _repos = [];

    public void Dispose() => _repos.ForEach(repo => repo.Dispose());

    private static async Task CommitAsync(TempRepo repo, string path, string content, string message)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", "--", path);
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    /// <summary>
    /// "feature" has three commits (a.txt, README.md, b.txt); main (checked out) changed README.md, so with
    /// <paramref name="conflict"/> picking all three stops at commit 2 of 3.
    /// </summary>
    private async Task<TempRepo> DivergedAsync(bool conflict = true)
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "a.txt", "a\n", "feature a");
        await CommitAsync(repo, conflict ? "README.md" : "r.txt", "feature side\n", "feature readme");
        await CommitAsync(repo, "b.txt", "b\n", "feature b");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "README.md", "main side\n", "main readme");
        await repo.GitAsync("tag", "start");
        return repo;
    }

    private static async Task<string> RevAsync(TempRepo repo, string name) => (await repo.GitAsync("rev-parse", name)).Trim();

    private static async Task<string[]> SubjectsAsync(TempRepo repo, string range) =>
        (await repo.GitAsync("log", "--format=%s", "--reverse", range)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private async Task<GitOperationProgress?> OperationAsync(TempRepo repo) => (await _status.GetStatusAsync(repo.Root, repo.Executable)).Operation;

    private Task<CherryPickPreview> CandidatesAsync(TempRepo repo) => _service.CandidatesAsync(repo.Root, Feature, repo.Executable);

    private Task<RebaseResult> PickAsync(TempRepo repo, IReadOnlyList<string> ids, bool sourceLine = false, bool clear = false) =>
        _service.CherryPickAsync(repo.Root, new CherryPickRequest(ids, sourceLine, clear), repo.Executable);

    private static IReadOnlyList<string> Ids(CherryPickPreview preview) => preview.Candidates.Select(candidate => candidate.Commit.Id).ToList();

    [Fact]
    public async Task Several_commits_are_applied_oldest_first_whatever_the_tick_order()
    {
        var repo = await DivergedAsync(conflict: false);
        var candidates = await CandidatesAsync(repo);
        Assert.Equal(["feature b", "feature readme", "feature a"], candidates.Candidates.Select(candidate => candidate.Commit.Subject));
        Assert.False(candidates.HasLeftover);
        Assert.Equal((await RevAsync(repo, "HEAD"), 0), (candidates.HeadId, candidates.More));

        var preview = await _service.PreviewPickAsync(repo.Root, candidates, Ids(candidates), repo.Executable);
        var result = await PickAsync(repo, [.. Ids(candidates).Reverse().Skip(1), Ids(candidates)[2]], sourceLine: true);

        Assert.Null(preview.StopsAt);
        Assert.Null(preview.UnknownReason);
        Assert.Equal((RebaseOutcome.Replayed, 3, 3), (result.Outcome, result.Total, result.Added));
        Assert.Equal(["feature a", "feature readme", "feature b"], await SubjectsAsync(repo, "start..HEAD"));
        Assert.Contains("(cherry picked from commit", await repo.GitAsync("log", "-1", "--format=%B"), StringComparison.Ordinal);
        Assert.Null(await OperationAsync(repo));
    }

    [Fact]
    public async Task A_multi_pick_stops_at_commit_2_of_3_as_previewed_with_the_remaining_count()
    {
        var repo = await DivergedAsync();
        var candidates = await CandidatesAsync(repo);
        var preview = await _service.PreviewPickAsync(repo.Root, candidates, Ids(candidates), repo.Executable);
        Assert.Equal("start", (await repo.GitAsync("describe", "--tags", "--exact-match", "HEAD")).Trim());
        Assert.Empty((await repo.GitAsync("status", "--porcelain")).Trim());

        var result = await PickAsync(repo, Ids(candidates));

        Assert.Equal((2, "feature readme"), (preview.StopsAt!.Step, preview.StopsAt.Commit.Subject));
        Assert.Equal((RebaseOutcome.Stopped, 2, 3, 1), (result.Outcome, result.Step, result.Total, result.Added));
        Assert.Equal(preview.StopsAt.Paths, result.ConflictPaths);
        var operation = (await OperationAsync(repo))!;
        Assert.Equal((GitOperationKind.CherryPick, "feature readme", 1), (operation.Kind, operation.CurrentSubject, operation.Remaining));

        repo.Write("README.md", "resolved\n");
        await repo.GitAsync("add", "README.md");
        var finished = await _steps.ContinueAsync(repo.Root, GitOperationKind.CherryPick, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, finished.Outcome);
        Assert.Equal(["feature a", "feature readme", "feature b"], await SubjectsAsync(repo, "start..HEAD"));
    }

    [Fact]
    public async Task An_already_applied_commit_is_flagged_and_dropped_when_picked_anyway()
    {
        var repo = await DivergedAsync(conflict: false);
        await repo.GitAsync("cherry-pick", "feature~2");
        var head = await RevAsync(repo, "HEAD");

        var candidates = await CandidatesAsync(repo);
        var result = await PickAsync(repo, Ids(candidates));

        Assert.Equal([false, false, true], candidates.Candidates.Select(candidate => candidate.AlreadyApplied));
        Assert.Equal((RebaseOutcome.Replayed, 3, 2), (result.Outcome, result.Total, result.Added));
        Assert.Equal(["feature readme", "feature b"], await SubjectsAsync(repo, head + "..HEAD"));
    }

    [Fact]
    public async Task Merges_on_the_branch_are_listed_as_merges()
    {
        var repo = await DivergedAsync(conflict: false);
        await repo.GitAsync("switch", "-q", "-c", "side", "feature~1");
        await CommitAsync(repo, "side.txt", "s\n", "side work");
        await repo.GitAsync("switch", "-q", "feature");
        await repo.GitAsync("merge", "-q", "--no-ff", "--no-edit", "side");
        await repo.GitAsync("switch", "-q", "main");

        var candidates = await CandidatesAsync(repo);

        var merge = Assert.Single(candidates.Candidates, candidate => candidate.IsMerge);
        Assert.False(merge.CanPick);
        Assert.Equal(5, candidates.Candidates.Count);
    }

    [Fact]
    public async Task A_pick_left_empty_by_its_resolution_continues_as_empty_then_skips()
    {
        var repo = await DivergedAsync();
        var candidates = await CandidatesAsync(repo);
        await PickAsync(repo, Ids(candidates));
        await repo.GitAsync("checkout", "--ours", "README.md");
        await repo.GitAsync("add", "README.md");
        var head = await RevAsync(repo, "HEAD");

        var empty = await _steps.ContinueAsync(repo.Root, GitOperationKind.CherryPick, repo.Executable);

        Assert.Equal(RebaseOutcome.Empty, empty.Outcome);
        Assert.Equal(head, await RevAsync(repo, "HEAD"));
        Assert.Equal(GitOperationKind.CherryPick, (await OperationAsync(repo))!.Kind);

        var skipped = await _steps.SkipAsync(repo.Root, GitOperationKind.CherryPick, repo.Executable);

        Assert.Equal(RebaseOutcome.Replayed, skipped.Outcome);
        Assert.Equal(["feature a", "feature b"], await SubjectsAsync(repo, "start..HEAD"));
        Assert.Null(await OperationAsync(repo));
    }

    [Fact]
    public async Task A_merge_is_reverted_against_its_first_parent()
    {
        var repo = await DivergedAsync(conflict: false);
        await repo.GitAsync("merge", "-q", "--no-ff", "--no-edit", "feature");
        var merge = await RevAsync(repo, "HEAD");

        var preview = await _service.PreviewRevertAsync(repo.Root, merge, repo.Executable);
        var withoutMainline = await Assert.ThrowsAsync<GitCommandException>(
            () => _service.RevertAsync(repo.Root, new RevertRequest(merge, null), repo.Executable));
        var result = await _service.RevertAsync(repo.Root, new RevertRequest(merge, 1), repo.Executable);

        Assert.True(preview.IsMerge);
        Assert.Equal("feature", preview.MergedName);
        Assert.Null(preview.StopsAt);
        Assert.True(withoutMainline.IsRefusal);
        Assert.Equal((RebaseOutcome.Replayed, 1), (result.Outcome, result.Added));
        Assert.False(repo.Exists("a.txt"));
        Assert.Equal("Revert \"Merge branch 'feature'\"", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
    }

    [Fact]
    public async Task A_conflicting_revert_stops_as_previewed()
    {
        var repo = await DivergedAsync();
        var target = await RevAsync(repo, "HEAD");
        await CommitAsync(repo, "README.md", "main again\n", "main readme again");

        var preview = await _service.PreviewRevertAsync(repo.Root, target, repo.Executable);
        var result = await _service.RevertAsync(repo.Root, new RevertRequest(target, null), repo.Executable);

        Assert.False(preview.IsMerge);
        Assert.Equal(["README.md"], preview.StopsAt!.Paths);
        Assert.Equal((RebaseOutcome.Stopped, 1, 1), (result.Outcome, result.Step, result.Total));
        Assert.Equal(["README.md"], result.ConflictPaths);
        Assert.Equal((GitOperationKind.Revert, 0), ((await OperationAsync(repo))!.Kind, (await OperationAsync(repo))!.Remaining));
    }

    [Fact]
    public async Task A_pick_touching_a_dirty_file_is_refused_and_changes_nothing()
    {
        var repo = await DivergedAsync(conflict: false);
        repo.Write("a.txt", "my own a\n");
        await repo.GitAsync("add", "a.txt");
        await repo.GitAsync("commit", "-q", "-m", "main a");
        repo.Write("a.txt", "my edit\n");
        var head = await RevAsync(repo, "HEAD");
        var candidates = await CandidatesAsync(repo);

        var refused = await Assert.ThrowsAsync<GitCommandException>(() => PickAsync(repo, [Ids(candidates)[2]]));

        Assert.True(refused.IsRefusal);
        Assert.Equal(128, refused.ExitCode);
        Assert.Equal(head, await RevAsync(repo, "HEAD"));
        Assert.Equal("my edit\n", repo.Read("a.txt"));
        Assert.Null(await OperationAsync(repo));
    }

    [Fact]
    public async Task A_leftover_list_is_reported_and_cleared_before_a_multi_pick()
    {
        var repo = await DivergedAsync();
        await repo.TryGitAsync("cherry-pick", "feature~2", "feature~1", "feature");
        await repo.GitAsync("reset", "-q", "--hard", "start");
        Assert.Null(await OperationAsync(repo));

        var candidates = await CandidatesAsync(repo);
        var withoutConsent = await Assert.ThrowsAsync<GitCommandException>(() => PickAsync(repo, [Ids(candidates)[0], Ids(candidates)[2]]));
        var result = await PickAsync(repo, [Ids(candidates)[0], Ids(candidates)[2]], clear: true);

        Assert.True(candidates.HasLeftover);
        Assert.True(withoutConsent.IsRefusal);
        Assert.Equal((RebaseOutcome.Replayed, 2), (result.Outcome, result.Added));
        Assert.False((await CandidatesAsync(repo)).HasLeftover);
    }
}
