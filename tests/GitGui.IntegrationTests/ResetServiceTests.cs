using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary><c>GitCommitActionService</c> previews, runs and undoes a reset against real Git.</summary>
public sealed class ResetServiceTests : IDisposable
{
    private static readonly GitProcessRunner Runner = new();
    private readonly GitCommitActionService _service = new(Runner);
    private readonly List<TempRepo> _repos = [];

    public void Dispose() => _repos.ForEach(repo => repo.Dispose());

    private static async Task CommitAsync(TempRepo repo, string path, string content, string message)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", "--", path);
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    private static async Task<string> RevAsync(TempRepo repo, string name) => (await repo.GitAsync("rev-parse", name)).Trim();

    private static async Task<string[]> NamesAsync(TempRepo repo, params string[] arguments) =>
        (await repo.GitAsync(["diff", "--name-only", .. arguments])).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// "base" adds a.txt and b.txt; two commits then change them. Uncommitted: README.md staged, a.txt changed again unstaged.
    /// Returns the base commit, the reset target.
    /// </summary>
    private async Task<(TempRepo Repo, string Base)> TwoLeavingAsync()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        repo.Write("a.txt", "1\n");
        repo.Write("b.txt", "1\n");
        await repo.GitAsync("add", "a.txt", "b.txt");
        await repo.GitAsync("commit", "-q", "-m", "base");
        var target = await RevAsync(repo, "HEAD");
        await CommitAsync(repo, "a.txt", "2\n", "change a");
        await CommitAsync(repo, "b.txt", "2\n", "change b");
        repo.Write("README.md", "staged\n");
        await repo.GitAsync("add", "README.md");
        repo.Write("a.txt", "3\n");
        return (repo, target);
    }

    private Task<ResetResult> ResetAsync(TempRepo repo, string target, ResetMode mode, bool backUp = false) =>
        _service.ResetAsync(repo.Root, new ResetRequest(target, mode, backUp), repo.Executable);

    [Fact]
    public async Task The_preview_lists_the_leaving_commits_and_the_uncommitted_files()
    {
        var (repo, target) = await TwoLeavingAsync();

        var preview = await _service.ResetPreviewAsync(repo.Root, target[..7], repo.Executable);

        Assert.Equal((await RevAsync(repo, "HEAD"), target), (preview.HeadId, preview.TargetId));
        Assert.Equal(["change b", "change a"], preview.Leaving.Select(commit => commit.Subject));
        Assert.Equal((2, 0, 2, 0, null), (preview.LeavingCount, preview.Forward, preview.Unique, preview.Pushed, preview.Upstream));
        Assert.Equal(["README.md", "a.txt"], preview.LostPaths);
        Assert.Empty(preview.OverwrittenUntracked);
    }

    [Fact]
    public async Task Soft_keeps_the_leaving_changes_and_the_staged_work_staged()
    {
        var (repo, target) = await TwoLeavingAsync();
        var head = await RevAsync(repo, "HEAD");

        var result = await ResetAsync(repo, target, ResetMode.Soft);

        Assert.Equal((head, null, "refs/heads/main"), (result.OldHeadId, result.Backup, result.Branch));
        Assert.Equal(target, await RevAsync(repo, "HEAD"));
        Assert.Equal(["README.md", "a.txt", "b.txt"], await NamesAsync(repo, "--cached"));
        Assert.Equal(["a.txt"], await NamesAsync(repo));
        Assert.Equal("3\n", repo.Read("a.txt"));
    }

    [Fact]
    public async Task Mixed_keeps_everything_in_the_files_with_nothing_staged()
    {
        var (repo, target) = await TwoLeavingAsync();

        await ResetAsync(repo, target, ResetMode.Mixed);

        Assert.Equal(target, await RevAsync(repo, "HEAD"));
        Assert.Empty(await NamesAsync(repo, "--cached"));
        Assert.Equal(["README.md", "a.txt", "b.txt"], await NamesAsync(repo));
        Assert.Equal(("3\n", "2\n"), (repo.Read("a.txt"), repo.Read("b.txt")));
    }

    [Fact]
    public async Task Hard_without_a_backup_drops_tracked_changes_and_keeps_untracked_files()
    {
        var (repo, target) = await TwoLeavingAsync();
        repo.Write("notes.txt", "mine\n");

        var result = await ResetAsync(repo, target, ResetMode.Hard);

        Assert.Null(result.Backup);
        Assert.Equal(("1\n", "1\n", "# readme\n"), (repo.Read("a.txt"), repo.Read("b.txt"), repo.Read("README.md")));
        Assert.Equal("?? notes.txt", (await repo.GitAsync("status", "--porcelain")).Trim());
        Assert.Empty((await repo.GitAsync("stash", "list")).Trim());
    }

    [Fact]
    public async Task Hard_with_a_backup_stores_a_stash_first_and_reports_the_untracked_file_it_replaces()
    {
        var (repo, target) = await TwoLeavingAsync();
        await repo.GitAsync("reset", "-q");
        await repo.GitAsync("rm", "-q", "--cached", "b.txt");
        await repo.GitAsync("commit", "-q", "-m", "stop tracking b");
        await repo.GitAsync("add", "README.md");
        repo.Write("b.txt", "untracked now\n");

        var preview = await _service.ResetPreviewAsync(repo.Root, target, repo.Executable);
        var result = await ResetAsync(repo, target, ResetMode.Hard, backUp: true);

        Assert.Equal(["b.txt"], preview.OverwrittenUntracked);
        Assert.Equal(["README.md", "a.txt"], preview.LostPaths);
        Assert.Equal("stash@{0}", result.Backup);
        Assert.Equal($"stash@{{0}}: GitGui backup before reset to {target[..7]}", (await repo.GitAsync("stash", "list")).Trim());
        Assert.Equal(["README.md", "a.txt"], (await repo.GitAsync("stash", "show", "--name-only", "stash@{0}")).Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(("1\n", "1\n"), (repo.Read("a.txt"), repo.Read("b.txt")));
        Assert.Empty((await repo.GitAsync("status", "--porcelain")).Trim());
    }

    [Fact]
    public async Task Hard_with_a_backup_and_nothing_uncommitted_makes_no_stash()
    {
        var (repo, target) = await TwoLeavingAsync();
        await repo.GitAsync("reset", "-q", "--hard");

        var result = await ResetAsync(repo, target, ResetMode.Hard, backUp: true);

        Assert.Null(result.Backup);
        Assert.Equal(target, await RevAsync(repo, "HEAD"));
        Assert.Empty((await repo.GitAsync("stash", "list")).Trim());
    }

    [Fact]
    public async Task Unique_and_pushed_counts_follow_other_branches_and_the_upstream()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.AddRange([local, origin]);
        var target = await RevAsync(local, "HEAD");
        await CommitAsync(local, "a.txt", "a\n", "pushed 1");
        await CommitAsync(local, "b.txt", "b\n", "pushed 2");
        await local.GitAsync("push", "-q", "origin", "main");
        await CommitAsync(local, "c.txt", "c\n", "on other");
        await local.GitAsync("branch", "other");
        await CommitAsync(local, "d.txt", "d\n", "only here");

        var preview = await _service.ResetPreviewAsync(local.Root, target, local.Executable);

        Assert.Equal((4, 2, 1, "origin/main"), (preview.LeavingCount, preview.Pushed, preview.Unique, preview.Upstream));
    }

    [Fact]
    public async Task A_detached_head_moves_without_touching_any_branch()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        var target = await RevAsync(repo, "HEAD");
        await CommitAsync(repo, "a.txt", "a\n", "on main");
        await repo.GitAsync("switch", "-q", "--detach");
        await CommitAsync(repo, "b.txt", "b\n", "detached");
        var main = await RevAsync(repo, "main");

        var preview = await _service.ResetPreviewAsync(repo.Root, target, repo.Executable);
        var result = await ResetAsync(repo, target, ResetMode.Mixed);

        Assert.Equal((2, 1, null), (preview.LeavingCount, preview.Unique, preview.Upstream));
        Assert.Null(result.Branch);
        Assert.Equal(target, await RevAsync(repo, "HEAD"));
        Assert.Equal(main, await RevAsync(repo, "main"));
        Assert.NotEqual(0, (await repo.TryGitAsync("symbolic-ref", "-q", "HEAD")).ExitCode);
    }

    [Fact]
    public async Task Resetting_to_the_upstream_moves_forward_or_back()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.AddRange([local, origin]);
        var other = await TempRepo.CloneAsync(origin);
        _repos.Add(other);
        await CommitAsync(other, "x.txt", "x\n", "theirs 1");
        await CommitAsync(other, "y.txt", "y\n", "theirs 2");
        await other.GitAsync("push", "-q", "origin", "main");
        await local.GitAsync("fetch", "-q", "origin");
        var upstream = await RevAsync(local, "origin/main");

        var forward = await _service.ResetPreviewAsync(local.Root, upstream, local.Executable);
        await ResetAsync(local, upstream, ResetMode.Hard, backUp: true);
        Assert.Equal((0, 2, 0), (forward.LeavingCount, forward.Forward, forward.Leaving.Count));
        Assert.Equal(upstream, await RevAsync(local, "HEAD"));
        Assert.Empty((await local.GitAsync("status", "--porcelain")).Trim());

        await CommitAsync(local, "l1.txt", "1\n", "mine 1");
        await CommitAsync(local, "l2.txt", "2\n", "mine 2");
        var back = await _service.ResetPreviewAsync(local.Root, upstream, local.Executable);
        await ResetAsync(local, upstream, ResetMode.Soft);
        Assert.Equal((2, 0, 0, 2), (back.LeavingCount, back.Forward, back.Pushed, back.Unique));
        Assert.Equal(upstream, await RevAsync(local, "HEAD"));
        Assert.Equal(["l1.txt", "l2.txt"], await NamesAsync(local, "--cached"));
    }

    [Fact]
    public async Task Undo_puts_the_branch_back_and_keeps_the_changes()
    {
        var (repo, target) = await TwoLeavingAsync();
        var head = await RevAsync(repo, "HEAD");
        var request = new ResetRequest(target, ResetMode.Mixed, false);
        var result = await _service.ResetAsync(repo.Root, request, repo.Executable);

        await _service.UndoResetAsync(repo.Root, request, result, repo.Executable);

        Assert.Equal(head, await RevAsync(repo, "HEAD"));
        Assert.Empty(await NamesAsync(repo, "--cached"));
        Assert.Equal(["README.md", "a.txt"], await NamesAsync(repo));
        Assert.Equal("3\n", repo.Read("a.txt"));
    }

    [Fact]
    public async Task Undo_is_refused_once_HEAD_has_moved()
    {
        var (repo, target) = await TwoLeavingAsync();
        var request = new ResetRequest(target, ResetMode.Soft, false);
        var result = await _service.ResetAsync(repo.Root, request, repo.Executable);
        await repo.GitAsync("commit", "-q", "-m", "new work");
        var moved = await RevAsync(repo, "HEAD");

        var error = await Assert.ThrowsAsync<GitCommandException>(() => _service.UndoResetAsync(repo.Root, request, result, repo.Executable));

        Assert.True(error.IsRefusal);
        Assert.Equal(moved, await RevAsync(repo, "HEAD"));
    }

    [Fact]
    public async Task Undo_is_refused_on_another_branch_at_the_target()
    {
        var (repo, target) = await TwoLeavingAsync();
        var request = new ResetRequest(target, ResetMode.Mixed, false);
        var result = await _service.ResetAsync(repo.Root, request, repo.Executable);
        await repo.GitAsync("switch", "-q", "-c", "elsewhere");

        var error = await Assert.ThrowsAsync<GitCommandException>(() => _service.UndoResetAsync(repo.Root, request, result, repo.Executable));

        Assert.True(error.IsRefusal);
        Assert.Equal(target, await RevAsync(repo, "elsewhere"));
    }

    [Fact]
    public async Task A_target_that_names_no_commit_is_refused()
    {
        var (repo, _) = await TwoLeavingAsync();

        var error = await Assert.ThrowsAsync<GitCommandException>(
            () => _service.ResetPreviewAsync(repo.Root, "0123456789abcdef0123456789abcdef01234567", repo.Executable));

        Assert.True(error.IsRefusal);
    }
}
