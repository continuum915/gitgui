using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary><c>GitMergeService</c> previews and merges against real Git.</summary>
public sealed class MergeServiceTests : IDisposable
{
    private const string Feature = "refs/heads/feature";
    private static readonly GitProcessRunner Runner = new();
    private readonly GitMergeService _service = new(Runner);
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

    /// <summary>"feature" two commits ahead of main (on feature.txt); with <paramref name="diverge"/>, main gets its own commit.</summary>
    private async Task<TempRepo> FeatureAsync(bool diverge = false, bool conflict = false)
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "feature.txt", "one\n", "feature one");
        await CommitAsync(repo, conflict ? "README.md" : "feature.txt", "feature side\n", "feature two");
        await repo.GitAsync("switch", "-q", "main");
        if (diverge)
        {
            await CommitAsync(repo, conflict ? "README.md" : "main.txt", "main side\n", "main work");
        }

        return repo;
    }

    private Task<MergePreview> PreviewAsync(TempRepo repo, string source = Feature, GitExecutableInfo? executable = null) =>
        _service.PreviewAsync(repo.Root, source, executable ?? repo.Executable);

    private Task<MergeResult> MergeAsync(TempRepo repo, MergeMode mode = MergeMode.Default, bool autoStash = false, string source = Feature) =>
        _service.MergeAsync(repo.Root, new MergeRequest(source, mode, autoStash), repo.Executable);

    private static async Task<string> RevAsync(TempRepo repo, string name) => (await repo.GitAsync("rev-parse", name)).Trim();

    private static async Task<int> ParentCountAsync(TempRepo repo) =>
        (await repo.GitAsync("rev-list", "--parents", "-n", "1", "HEAD")).Trim().Split(' ').Length - 1;

    private static async Task<int> StashCountAsync(TempRepo repo) =>
        (await repo.GitAsync("stash", "list")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

    [Fact]
    public async Task A_branch_already_in_head_previews_as_up_to_date()
    {
        var repo = await FeatureAsync();
        await repo.GitAsync("merge", "-q", "--ff-only", "feature");

        var preview = await PreviewAsync(repo);

        Assert.Equal((MergePreviewKind.UpToDate, 0), (preview.Kind, preview.CommitCount));
        Assert.Equal(await RevAsync(repo, "HEAD"), preview.Commits.HeadId);
    }

    [Fact]
    public async Task A_branch_ahead_previews_as_fast_forward_with_its_commit_count()
    {
        var repo = await FeatureAsync();

        var preview = await PreviewAsync(repo);

        Assert.Equal((MergePreviewKind.FastForward, 2), (preview.Kind, preview.CommitCount));
        Assert.Equal(await RevAsync(repo, "feature"), preview.Commits.SourceId);
    }

    [Fact]
    public async Task Diverged_branches_touching_different_files_preview_as_clean()
    {
        var repo = await FeatureAsync(diverge: true);

        var preview = await PreviewAsync(repo);

        Assert.Equal((MergePreviewKind.Clean, 2), (preview.Kind, preview.CommitCount));
        Assert.Empty(preview.ConflictPaths);
    }

    [Fact]
    public async Task A_conflicting_merge_previews_its_paths_and_changes_nothing()
    {
        var repo = await FeatureAsync(diverge: true, conflict: true);
        var head = await RevAsync(repo, "HEAD");

        var preview = await PreviewAsync(repo);

        Assert.Equal(MergePreviewKind.Conflicts, preview.Kind);
        Assert.Equal("README.md", Assert.Single(preview.ConflictPaths));
        Assert.Equal(head, await RevAsync(repo, "HEAD"));
        Assert.Empty((await repo.GitAsync("status", "--porcelain")).Trim());
        Assert.False((await repo.TryGitAsync("rev-parse", "--verify", "--quiet", "MERGE_HEAD")).ExitCode == 0);
    }

    [Fact]
    public async Task Git_older_than_2_38_previews_a_real_merge_as_unknown()
    {
        var repo = await FeatureAsync(diverge: true, conflict: true);

        var preview = await PreviewAsync(repo, executable: repo.Executable with { Version = "2.30.1" });

        Assert.Equal((MergePreviewKind.Unknown, 2), (preview.Kind, preview.CommitCount));
    }

    [Fact]
    public async Task A_branch_with_no_shared_history_previews_as_unrelated_and_merging_it_is_refused()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "--orphan", "feature");
        await CommitAsync(repo, "other.txt", "other\n", "other root");
        await repo.GitAsync("switch", "-q", "main");

        Assert.Equal(MergePreviewKind.Unrelated, (await PreviewAsync(repo)).Kind);
        var refused = await Assert.ThrowsAsync<GitCommandException>(() => MergeAsync(repo));
        Assert.True(refused.IsRefusal);
    }

    [Fact]
    public async Task An_unborn_head_or_a_missing_source_is_refused()
    {
        var empty = await TempRepo.CreateAsync();
        _repos.Add(empty);
        var unborn = await Assert.ThrowsAsync<GitCommandException>(() => PreviewAsync(empty));
        Assert.True(unborn.IsRefusal);

        var repo = await RepoAsync();
        var missing = await Assert.ThrowsAsync<GitCommandException>(() => PreviewAsync(repo, "refs/heads/gone"));
        Assert.True(missing.IsRefusal);
        await Assert.ThrowsAsync<ArgumentException>(() => PreviewAsync(repo, "--all"));
    }

    [Fact]
    public async Task Default_mode_fast_forwards_even_when_merge_ff_is_false()
    {
        var repo = await FeatureAsync();
        await repo.GitAsync("config", "merge.ff", "false");

        var result = await MergeAsync(repo);

        Assert.Equal(MergeOutcome.FastForwarded, result.Outcome);
        Assert.Equal(await RevAsync(repo, "feature"), await RevAsync(repo, "HEAD"));
    }

    [Fact]
    public async Task Default_mode_on_diverged_branches_creates_a_merge_commit_with_git_s_message()
    {
        var repo = await FeatureAsync(diverge: true);

        var result = await MergeAsync(repo);

        Assert.Equal(MergeOutcome.Committed, result.Outcome);
        Assert.Equal(2, await ParentCountAsync(repo));
        Assert.StartsWith("Merge branch 'feature'", (await repo.GitAsync("log", "-1", "--format=%s")).Trim());
    }

    [Fact]
    public async Task No_fast_forward_mode_creates_a_merge_commit_even_when_a_fast_forward_is_possible()
    {
        var repo = await FeatureAsync();

        var result = await MergeAsync(repo, MergeMode.NoFastForward);

        Assert.Equal(MergeOutcome.Committed, result.Outcome);
        Assert.Equal(2, await ParentCountAsync(repo));
    }

    [Fact]
    public async Task Squash_mode_stages_the_changes_without_committing_and_prepares_a_message()
    {
        var repo = await FeatureAsync(diverge: true);
        var head = await RevAsync(repo, "HEAD");

        var result = await MergeAsync(repo, MergeMode.Squash);

        Assert.Equal(MergeOutcome.Squashed, result.Outcome);
        Assert.Equal(head, await RevAsync(repo, "HEAD"));
        Assert.Equal("feature.txt", (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());
        var message = await _service.ReadMergeMessageAsync(repo.Root, repo.Executable);
        Assert.StartsWith("Squashed commit of the following:", message);
    }

    [Fact]
    public async Task Fast_forward_only_on_diverged_branches_is_refused_and_changes_nothing()
    {
        var repo = await FeatureAsync(diverge: true);
        var head = await RevAsync(repo, "HEAD");

        var refused = await Assert.ThrowsAsync<GitCommandException>(() => MergeAsync(repo, MergeMode.FastForwardOnly));

        Assert.True(refused.IsRefusal);
        Assert.Contains("fast-forward is not possible", refused.Message);
        Assert.Equal(head, await RevAsync(repo, "HEAD"));
    }

    [Fact]
    public async Task Conflicts_leave_the_merge_in_progress_with_git_s_message_minus_comments()
    {
        var repo = await FeatureAsync(diverge: true, conflict: true);

        var result = await MergeAsync(repo);

        Assert.Equal(MergeOutcome.Conflicted, result.Outcome);
        Assert.Equal("README.md", Assert.Single(result.ConflictPaths));
        Assert.Equal(0, (await repo.TryGitAsync("rev-parse", "--verify", "--quiet", "MERGE_HEAD")).ExitCode);
        var message = await _service.ReadMergeMessageAsync(repo.Root, repo.Executable);
        Assert.Equal("Merge branch 'feature'", message);
    }

    [Fact]
    public async Task A_dirty_file_the_merge_would_overwrite_is_refused_without_autostash_and_kept()
    {
        var repo = await FeatureAsync();
        repo.Write("feature.txt", "my local edit\n");

        var refused = await Assert.ThrowsAsync<GitCommandException>(() => MergeAsync(repo));

        Assert.True(refused.IsRefusal);
        Assert.Contains("overwrite uncommitted changes", refused.Message);
        Assert.Equal("my local edit\n", repo.Read("feature.txt"));
    }

    [Fact]
    public async Task Autostash_puts_local_edits_back_after_a_clean_merge_and_leaves_no_stash()
    {
        var repo = await FeatureAsync(diverge: true);
        repo.Write("README.md", "# local edit\n");

        var result = await MergeAsync(repo, autoStash: true);

        Assert.Equal(MergeOutcome.Committed, result.Outcome);
        Assert.False(result.AutostashConflicted);
        Assert.Equal("# local edit\n", repo.Read("README.md"));
        Assert.Equal(0, await StashCountAsync(repo));
    }

    [Fact]
    public async Task Autostash_that_cannot_be_restored_is_reported_and_kept_as_a_stash()
    {
        var repo = await FeatureAsync(conflict: true);
        repo.Write("scratch.txt", "older\n");
        await repo.GitAsync("stash", "push", "-q", "--include-untracked", "-m", "older stash");
        repo.Write("README.md", "# local edit\n");

        var result = await MergeAsync(repo, autoStash: true);

        Assert.Equal(MergeOutcome.FastForwarded, result.Outcome);
        Assert.True(result.AutostashConflicted);
        Assert.Equal("README.md", Assert.Single(result.ConflictPaths));
        Assert.Equal(2, await StashCountAsync(repo));
    }

    [Fact]
    public async Task A_remote_tracking_branch_merges_by_its_full_ref()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.AddRange([local, origin]);
        var other = await TempRepo.CloneAsync(origin);
        _repos.Add(other);
        await CommitAsync(other, "theirs.txt", "theirs\n", "their work");
        await other.GitAsync("push", "-q", "origin", "main");
        await local.GitAsync("fetch", "-q");

        var preview = await PreviewAsync(local, "refs/remotes/origin/main");
        Assert.Equal((MergePreviewKind.FastForward, 1), (preview.Kind, preview.CommitCount));
        var result = await MergeAsync(local, source: "refs/remotes/origin/main");

        Assert.Equal(MergeOutcome.FastForwarded, result.Outcome);
        Assert.Equal("theirs\n", local.Read("theirs.txt"));
    }

    [Fact]
    public async Task A_detached_head_can_merge()
    {
        var repo = await FeatureAsync(diverge: true);
        await repo.GitAsync("switch", "-q", "--detach", "main");

        var result = await MergeAsync(repo);

        Assert.Equal(MergeOutcome.Committed, result.Outcome);
        Assert.Equal(2, await ParentCountAsync(repo));
    }

    [Fact]
    public async Task A_branch_named_like_an_option_is_read_as_a_ref()
    {
        var repo = await FeatureAsync();
        await repo.GitAsync("update-ref", "refs/heads/-x", "feature");

        Assert.Equal(MergePreviewKind.FastForward, (await PreviewAsync(repo, "refs/heads/-x")).Kind);
        Assert.Equal(MergeOutcome.FastForwarded, (await MergeAsync(repo, source: "refs/heads/-x")).Outcome);
    }

    [Fact]
    public async Task A_tag_shadowing_the_branch_name_makes_the_merge_use_the_full_ref()
    {
        var repo = await FeatureAsync();
        await repo.GitAsync("tag", "feature", "main");

        var preview = await PreviewAsync(repo);
        var result = await MergeAsync(repo);

        Assert.Equal(Feature, preview.SourceArgument);
        Assert.Equal(MergeOutcome.FastForwarded, result.Outcome);
        Assert.Equal(await RevAsync(repo, "refs/heads/feature"), await RevAsync(repo, "HEAD"));
    }

    [Fact]
    public async Task A_remote_tracking_merge_commit_names_the_remote_branch()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.AddRange([local, origin]);
        var other = await TempRepo.CloneAsync(origin);
        _repos.Add(other);
        await CommitAsync(other, "theirs.txt", "theirs\n", "their work");
        await other.GitAsync("push", "-q", "origin", "main");
        await CommitAsync(local, "mine.txt", "mine\n", "my work");
        await local.GitAsync("fetch", "-q");

        Assert.Equal("origin/main", (await PreviewAsync(local, "refs/remotes/origin/main")).SourceArgument);
        Assert.Equal(MergeOutcome.Committed, (await MergeAsync(local, source: "refs/remotes/origin/main")).Outcome);
        Assert.Equal("Merge remote-tracking branch 'origin/main'", (await local.GitAsync("log", "-1", "--format=%s")).Trim());
    }

    [Fact]
    public async Task Reading_the_commits_matches_the_preview_until_a_side_moves()
    {
        var repo = await FeatureAsync(diverge: true);
        var preview = await PreviewAsync(repo);

        Assert.Equal(preview.Commits, await _service.ReadCommitsAsync(repo.Root, Feature, repo.Executable));
        await CommitAsync(repo, "later.txt", "later\n", "later on main");
        Assert.NotEqual(preview.Commits, await _service.ReadCommitsAsync(repo.Root, Feature, repo.Executable));
    }

    [Fact]
    public async Task Merging_what_is_already_in_head_reports_up_to_date()
    {
        var repo = await FeatureAsync();
        await repo.GitAsync("merge", "-q", "--ff-only", "feature");

        Assert.Equal(MergeOutcome.UpToDate, (await MergeAsync(repo)).Outcome);
        Assert.Equal(MergeOutcome.UpToDate, (await MergeAsync(repo, MergeMode.Squash)).Outcome);
    }
}
