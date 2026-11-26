using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary><c>GitCompareService</c> snapshots, resolves, lists, diffs and checks conflicts against real Git.</summary>
public sealed class CompareServiceTests : IDisposable
{
    private static readonly GitProcessRunner Runner = new();
    private readonly GitCompareService _service = new(Runner);
    private readonly List<TempRepo> _repos = [];
    private readonly List<string> _folders = [];

    public void Dispose()
    {
        _repos.ForEach(repo => repo.Dispose());
        foreach (var folder in _folders.Where(Directory.Exists))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // Best effort.
            }
        }
    }

    private async Task<TempRepo> RepoAsync(bool withInitialCommit = true)
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit);
        _repos.Add(repo);
        return repo;
    }

    private static async Task CommitAsync(TempRepo repo, string path, string content, string message)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", "--", path);
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    /// <summary>A second worktree of <paramref name="repo"/> on a new branch "other", forked from main.</summary>
    private async Task<string> OtherWorktreeAsync(TempRepo repo)
    {
        var path = repo.Root + ".other";
        _folders.Add(path);
        await repo.GitAsync("worktree", "add", "-q", "-b", "other", path);
        return path;
    }

    private static async Task<string> GitInAsync(TempRepo repo, string folder, params string[] arguments)
    {
        var result = await Runner.RunAsync(repo.Executable.ExecutablePath, folder, arguments);
        result.EnsureSuccess($"git {string.Join(' ', arguments)} failed");
        return result.StandardOutput;
    }

    private static void WriteIn(string folder, string relative, string content) => File.WriteAllText(Path.Combine(folder, relative), content);

    // CompareSnapshot names its temporary index files like this.
    private const string TemporaryIndexes = "gitgui-compare-*";

    private Task<CompareSide> SnapshotAsync(TempRepo repo, string folder, bool includeUncommitted = true) =>
        _service.SnapshotAsync(folder, includeUncommitted, repo.Executable);

    private async Task<IReadOnlyList<GitCommitFile>> FilesAsync(TempRepo repo, string from, string to) =>
        (await _service.ListAsync(repo.Root, from, to, repo.Executable)).Files;

    [Fact]
    public async Task A_snapshot_has_staged_unstaged_deleted_and_untracked_files_but_not_ignored_ones_and_changes_nothing()
    {
        var repo = await RepoAsync();
        await CommitAsync(repo, ".gitignore", "*.log\n", "ignore logs");
        await CommitAsync(repo, "gone.txt", "gone\n", "gone");
        repo.Write("staged.txt", "staged\n");
        await repo.GitAsync("add", "staged.txt");
        repo.Write("README.md", "# edited\n");
        File.Delete(Path.Combine(repo.Root, "gone.txt"));
        repo.Write("new.txt", "new\n");
        repo.Write("debug.log", "ignored\n");
        var indexBefore = await File.ReadAllBytesAsync(Path.Combine(repo.Root, ".git", "index"));
        var indexTime = File.GetLastWriteTimeUtc(Path.Combine(repo.Root, ".git", "index"));
        var statusBefore = await repo.GitAsync("status", "--porcelain=v1");
        var refsBefore = await repo.GitAsync("show-ref");

        var snapshot = await SnapshotAsync(repo, repo.Root);
        var head = await _service.ResolveAsync(repo.Root, "refs/heads/main", repo.Executable);
        var files = await FilesAsync(repo, head.TreeId, snapshot.TreeId);

        Assert.Equal(head.HeadId, snapshot.HeadId);
        Assert.Equal(4, snapshot.UncommittedCount);
        Assert.Equal(
            [("README.md", GitFileState.Modified), ("gone.txt", GitFileState.Deleted), ("new.txt", GitFileState.Added), ("staged.txt", GitFileState.Added)],
            files.Select(file => (file.Path, file.State)));
        Assert.Equal(indexBefore, await File.ReadAllBytesAsync(Path.Combine(repo.Root, ".git", "index")));
        Assert.Equal(indexTime, File.GetLastWriteTimeUtc(Path.Combine(repo.Root, ".git", "index")));
        Assert.Equal(statusBefore, await repo.GitAsync("status", "--porcelain=v1"));
        Assert.Equal(refsBefore, await repo.GitAsync("show-ref"));
        Assert.Empty(Directory.GetFiles(Path.Combine(repo.Root, ".git"), TemporaryIndexes));
    }

    [Fact]
    public async Task Without_uncommitted_changes_a_snapshot_is_the_head_commit()
    {
        var repo = await RepoAsync();
        repo.Write("README.md", "# edited\n");

        var snapshot = await SnapshotAsync(repo, repo.Root, includeUncommitted: false);
        var clean = await SnapshotAsync(repo, repo.Root, includeUncommitted: false);

        Assert.Equal((await repo.GitAsync("rev-parse", "HEAD^{tree}")).Trim(), snapshot.TreeId);
        Assert.False(snapshot.HasUncommitted);
        Assert.Equal(snapshot, clean);
    }

    [Fact]
    public async Task Another_worktree_is_snapshotted_in_its_own_folder_and_its_git_folder_keeps_no_temporary_index()
    {
        var repo = await RepoAsync();
        var other = await OtherWorktreeAsync(repo);
        WriteIn(other, "README.md", "# other edit\n");
        WriteIn(other, "wip.txt", "wip\n");
        var otherGitDir = (await GitInAsync(repo, other, "rev-parse", "--absolute-git-dir")).Trim();
        var indexBefore = await File.ReadAllBytesAsync(Path.Combine(otherGitDir, "index"));

        var snapshot = await SnapshotAsync(repo, other);
        var main = await SnapshotAsync(repo, repo.Root);
        var files = await FilesAsync(repo, main.TreeId, snapshot.TreeId);

        Assert.Equal(2, snapshot.UncommittedCount);
        Assert.Equal(["README.md", "wip.txt"], files.Select(file => file.Path));
        Assert.Equal(indexBefore, await File.ReadAllBytesAsync(Path.Combine(otherGitDir, "index")));
        Assert.Empty(Directory.GetFiles(otherGitDir, TemporaryIndexes));
    }

    [Fact]
    public async Task A_split_index_still_snapshots_correctly()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("config", "core.splitIndex", "true");
        await repo.GitAsync("update-index", "--split-index");
        await CommitAsync(repo, "a.txt", "a\n", "a");
        repo.Write("a.txt", "changed\n");
        repo.Write("b.txt", "b\n");

        var snapshot = await SnapshotAsync(repo, repo.Root);
        var head = await SnapshotAsync(repo, repo.Root, includeUncommitted: false);

        Assert.Equal(["a.txt", "b.txt"], (await FilesAsync(repo, head.TreeId, snapshot.TreeId)).Select(file => file.Path));
        Assert.Equal(" M a.txt\n?? b.txt\n", (await repo.GitAsync("status", "--porcelain=v1")).Replace("\r", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_unborn_branch_is_the_empty_tree_and_has_no_merge_base()
    {
        var repo = await RepoAsync(withInitialCommit: false);
        repo.Write("first.txt", "first\n");

        var bare = await SnapshotAsync(repo, repo.Root, includeUncommitted: false);
        var snapshot = await SnapshotAsync(repo, repo.Root);

        Assert.Null(bare.HeadId);
        Assert.Equal((await GitInAsync(repo, repo.Root, "hash-object", "-t", "tree", "/dev/null")).Trim(), bare.TreeId);
        Assert.Equal(1, snapshot.UncommittedCount);
        Assert.Equal(["first.txt"], (await FilesAsync(repo, bare.TreeId, snapshot.TreeId)).Select(file => file.Path));
        Assert.Null(await _service.MergeBaseAsync(repo.Root, snapshot.HeadId, snapshot.HeadId, repo.Executable));
        Assert.Equal(CompareConflictCheck.NoBase, (await _service.ConflictsAsync(repo.Root, snapshot, snapshot, repo.Executable)).Check);
    }

    [Fact]
    public async Task Branch_sides_resolve_local_and_remote_tracking_refs_and_count_commits_since_the_base()
    {
        var (repo, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.Add(repo);
        _repos.Add(origin);
        var forkedAt = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "f1.txt", "1\n", "f1");
        await CommitAsync(repo, "f2.txt", "2\n", "f2");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "m.txt", "m\n", "m");

        var main = await _service.ResolveAsync(repo.Root, "refs/heads/main", repo.Executable);
        var feature = await _service.ResolveAsync(repo.Root, "refs/heads/feature", repo.Executable);
        var remote = await _service.ResolveAsync(repo.Root, "refs/remotes/origin/main", repo.Executable);
        var fork = await _service.MergeBaseAsync(repo.Root, main.HeadId, feature.HeadId, repo.Executable);

        Assert.Equal(forkedAt, remote.HeadId);
        Assert.Equal(new CompareBase(forkedAt, 1, 2), fork);
        Assert.Equal(new CompareBase(main.HeadId!, 0, 0), await _service.MergeBaseAsync(repo.Root, main.HeadId, main.HeadId, repo.Executable));
        Assert.Equal(["f1.txt", "f2.txt", "m.txt"], (await FilesAsync(repo, main.TreeId, feature.TreeId)).Select(file => file.Path).Order());
        Assert.Empty(await FilesAsync(repo, main.TreeId, main.TreeId));
        var error = await Assert.ThrowsAsync<GitCommandException>(() => _service.ResolveAsync(repo.Root, "refs/heads/nope", repo.Executable));
        Assert.True(error.IsRefusal);
    }

    [Fact]
    public async Task A_rename_is_listed_once_with_its_original_path_and_its_counts()
    {
        var repo = await RepoAsync();
        await CommitAsync(repo, "old name.txt", "one\ntwo\nthree\nfour\n", "old");
        var before = await SnapshotAsync(repo, repo.Root, includeUncommitted: false);
        await repo.GitAsync("mv", "old name.txt", "new name.txt");
        repo.Write("new name.txt", "one\ntwo\nthree\nfour\nfive\n");

        var after = await SnapshotAsync(repo, repo.Root);
        var file = Assert.Single(await FilesAsync(repo, before.TreeId, after.TreeId));
        var diff = await _service.FileDiffAsync(repo.Root, before.TreeId, after.TreeId, file, repo.Executable);

        Assert.Equal(("new name.txt", "old name.txt", GitFileState.Renamed, 1, 0), (file.Path, file.OriginalPath, file.State, file.Added, file.Deleted));
        Assert.Equal(GitDiffKind.Text, diff.Kind);
        Assert.Contains("+five", diff.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_conflict_check_agrees_with_a_real_merge_and_includes_uncommitted_work()
    {
        var repo = await RepoAsync();
        var other = await OtherWorktreeAsync(repo);
        await CommitAsync(repo, "README.md", "# main side\n", "main readme");
        WriteIn(other, "README.md", "# other side, not committed\n");
        WriteIn(other, "clean.txt", "no conflict\n");

        var a = await SnapshotAsync(repo, repo.Root);
        var b = await SnapshotAsync(repo, other);
        var withWork = await _service.ConflictsAsync(repo.Root, a, b, repo.Executable);
        var committedOnly = await _service.ConflictsAsync(repo.Root, a, await SnapshotAsync(repo, other, includeUncommitted: false), repo.Executable);

        Assert.Equal(new[] { "README.md" }, withWork.Paths);
        Assert.Equal((CompareConflictCheck.Done, 0), (committedOnly.Check, committedOnly.Paths.Count));

        // A real merge of the same content conflicts in the same file.
        await GitInAsync(repo, other, "add", "-A");
        await GitInAsync(repo, other, "-c", "user.name=T", "-c", "user.email=t@e", "commit", "-q", "-m", "other work");
        var merge = await repo.TryGitAsync("merge", "--no-edit", "other");
        Assert.NotEqual(0, merge.ExitCode);
        Assert.Equal("README.md", (await repo.GitAsync("diff", "--name-only", "--diff-filter=U")).Trim());
        await repo.GitAsync("merge", "--abort");
    }

    [Fact]
    public async Task The_conflict_check_is_skipped_on_old_git_and_for_unrelated_histories()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "--orphan", "island");
        await CommitAsync(repo, "island.txt", "i\n", "island");
        var island = await _service.ResolveAsync(repo.Root, "refs/heads/island", repo.Executable);
        var main = await _service.ResolveAsync(repo.Root, "refs/heads/main", repo.Executable);
        var old = repo.Executable with { Version = "2.37.1" };

        Assert.Null(await _service.MergeBaseAsync(repo.Root, main.HeadId, island.HeadId, repo.Executable));
        Assert.Equal(CompareConflictCheck.NoBase, (await _service.ConflictsAsync(repo.Root, main, island, repo.Executable)).Check);
        Assert.Equal(CompareConflictCheck.TooOldGit, (await _service.ConflictsAsync(repo.Root, main, main, old)).Check);
    }

    [Fact]
    public async Task A_worktree_in_the_middle_of_a_conflicted_merge_is_snapshotted_as_it_stands()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "-c", "side");
        await CommitAsync(repo, "README.md", "side\n", "side");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "README.md", "main\n", "main");
        await repo.TryGitAsync("merge", "side");
        var statusBefore = await repo.GitAsync("status", "--porcelain=v1");

        var snapshot = await SnapshotAsync(repo, repo.Root);
        var head = await SnapshotAsync(repo, repo.Root, includeUncommitted: false);
        var diff = await _service.FileDiffAsync(repo.Root, head.TreeId, snapshot.TreeId, new GitCommitFile("README.md", null, GitFileState.Modified), repo.Executable);

        Assert.Contains("+<<<<<<<", diff.Text, StringComparison.Ordinal);
        Assert.Equal(GitOperationKind.Merge, snapshot.Operation);
        Assert.Equal(GitOperationKind.Merge, head.Operation);
        Assert.Equal(statusBefore, await repo.GitAsync("status", "--porcelain=v1"));
        Assert.True(File.Exists(Path.Combine(repo.Root, ".git", "MERGE_HEAD")));
    }

    [Fact]
    public async Task A_missing_worktree_folder_is_a_refusal()
    {
        var repo = await RepoAsync();
        var other = await OtherWorktreeAsync(repo);
        Directory.Delete(other, recursive: true);

        var error = await Assert.ThrowsAsync<GitCommandException>(() => SnapshotAsync(repo, other));

        Assert.True(error.IsRefusal);
        Assert.Contains("is gone", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_during_the_snapshot_leaves_no_temporary_index()
    {
        var repo = await RepoAsync();
        repo.Write("README.md", "# edited\n");
        using var cancel = new CancellationTokenSource();
        var service = new GitCompareService(new CancelOnAdd(Runner, cancel));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SnapshotAsync(repo.Root, includeUncommitted: true, repo.Executable, cancel.Token));

        Assert.Empty(Directory.GetFiles(Path.Combine(repo.Root, ".git"), TemporaryIndexes));
    }

    [Fact]
    public async Task Ids_that_are_not_hexadecimal_are_rejected_before_git_runs()
    {
        var repo = await RepoAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => _service.ListAsync(repo.Root, "--output=x", "HEAD", repo.Executable));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ResolveAsync(repo.Root, "--all", repo.Executable));
    }

    /// <summary>Cancels the token as <c>git add -A</c> starts, after the temporary index has been made.</summary>
    private sealed class CancelOnAdd(IGitProcessRunner inner, CancellationTokenSource cancel) : IGitProcessRunner
    {
        public Task<GitCommandResult> RunAsync(string executablePath, string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default, int? maxOutputChars = null) =>
            inner.RunAsync(executablePath, workingDirectory, arguments, cancellationToken, maxOutputChars);

        public Task<GitCommandResult> RunStreamingAsync(string executablePath, string workingDirectory, IReadOnlyList<string> arguments, Action<string> onErrorLine, CancellationToken cancellationToken = default) =>
            inner.RunStreamingAsync(executablePath, workingDirectory, arguments, onErrorLine, cancellationToken);

        public Task<GitBytesResult> RunBytesAsync(string executablePath, string workingDirectory, IReadOnlyList<string> arguments, byte[]? input, CancellationToken cancellationToken = default) =>
            inner.RunBytesAsync(executablePath, workingDirectory, arguments, input, cancellationToken);

        public Task<GitCommandResult> RunWithEnvironmentAsync(string executablePath, string workingDirectory, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken = default)
        {
            if (arguments.Contains("add"))
            {
                cancel.Cancel();
            }

            return inner.RunWithEnvironmentAsync(executablePath, workingDirectory, arguments, environment, cancellationToken);
        }
    }
}
