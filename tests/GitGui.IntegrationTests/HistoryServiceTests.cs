using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>History reads against real repositories.</summary>
public sealed class HistoryServiceTests
{
    private readonly GitHistoryService _history = new(new GitProcessRunner());

    private static async Task CommitAsync(TempRepo repo, string file, string content, string message)
    {
        repo.Write(file, content);
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    private Task<IReadOnlyList<GitCommitSummary>> LogAsync(TempRepo repo, int skip = 0, int take = 50) =>
        _history.GetLogAsync(repo.Root, HistoryQuery.Empty, skip, take, repo.Executable);

    [Fact]
    public async Task The_log_lists_commits_newest_first_with_parents()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "a.txt", "a\n", "add a");
        await CommitAsync(repo, "b.txt", "b\n", "add b");

        var log = await LogAsync(repo);

        Assert.Equal(["add b", "add a", "initial"], log.Select(c => c.Subject));
        Assert.Equal("Test User", log[0].AuthorName);
        Assert.Equal(log[1].Id, Assert.Single(log[0].ParentIds));
        Assert.True(log[2].IsRoot);
        Assert.Equal(8, log[0].ShortId.Length);
    }

    [Fact]
    public async Task Paging_skips_and_limits_without_overlap()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        for (var i = 1; i <= 4; i++)
        {
            await CommitAsync(repo, "f.txt", $"{i}\n", $"change {i}");
        }

        var first = await LogAsync(repo, 0, 2);
        var second = await LogAsync(repo, 2, 2);
        var past = await LogAsync(repo, 10, 2);

        Assert.Equal(["change 4", "change 3"], first.Select(c => c.Subject));
        Assert.Equal(["change 2", "change 1"], second.Select(c => c.Subject));
        Assert.Empty(past);
    }

    [Fact]
    public async Task A_repository_with_no_commits_has_an_empty_history_not_an_error()
    {
        using var repo = await TempRepo.CreateAsync();

        Assert.Empty(await LogAsync(repo));
    }

    [Fact]
    public async Task Non_ascii_subjects_authors_and_file_names_survive()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("config", "user.name", "Zoë Müller");
        await CommitAsync(repo, "café ☕.txt", "x\n", "Ünïcode — テスト");

        var log = await LogAsync(repo);
        var details = await _history.GetDetailsAsync(repo.Root, log[0].Id, repo.Executable);

        Assert.Equal("Ünïcode — テスト", log[0].Subject);
        Assert.Equal("Zoë Müller", log[0].AuthorName);
        Assert.Equal("café ☕.txt", Assert.Single(details.Files).Path);
    }

    [Fact]
    public async Task Details_include_the_full_message_and_changed_files_with_states()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "keep.txt", "k\n", "base");
        repo.Write("keep.txt", "k2\n");
        repo.Write("new.txt", "n\n");
        File.Delete(Path.Combine(repo.Root, "README.md"));
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", "subject line", "-m", "body paragraph\nsecond line");

        var head = (await LogAsync(repo, 0, 1))[0];
        var details = await _history.GetDetailsAsync(repo.Root, head.Id, repo.Executable);

        Assert.Contains("subject line", details.Body);
        Assert.Contains("body paragraph\nsecond line", details.Body);
        Assert.Equal(GitFileState.Modified, details.Files.Single(f => f.Path == "keep.txt").State);
        Assert.Equal(GitFileState.Added, details.Files.Single(f => f.Path == "new.txt").State);
        Assert.Equal(GitFileState.Deleted, details.Files.Single(f => f.Path == "README.md").State);
    }

    [Fact]
    public async Task Commits_carry_their_branches_remote_branches_and_tags()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "a.txt", "a\n", "second");
        var head = (await LogAsync(repo, 0, 1))[0].Id;
        var branch = (await repo.GitAsync("rev-parse", "--abbrev-ref", "HEAD")).Trim();
        await repo.GitAsync("branch", "feature/x");
        await repo.GitAsync("tag", "v1.0");
        await repo.GitAsync("tag", "-a", "v1.1", "-m", "annotated");
        await repo.GitAsync("update-ref", "refs/remotes/origin/main", head);
        await repo.GitAsync("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");

        var log = await LogAsync(repo);
        var details = await _history.GetDetailsAsync(repo.Root, head, repo.Executable);

        foreach (var refs in new[] { log[0].Refs, details.Summary.Refs })
        {
            Assert.Contains(new GitCommitRef(branch, GitRefKind.LocalBranch, IsHead: true), refs);
            Assert.Contains(new GitCommitRef("feature/x", GitRefKind.LocalBranch), refs);
            Assert.Contains(new GitCommitRef("origin/main", GitRefKind.RemoteBranch), refs);
            Assert.Contains(new GitCommitRef("v1.0", GitRefKind.Tag), refs);
            Assert.Contains(new GitCommitRef("v1.1", GitRefKind.Tag), refs);
            Assert.DoesNotContain(refs, r => r.Name.EndsWith("HEAD", StringComparison.Ordinal));
        }

        Assert.Empty(log[1].Refs);
    }

    [Fact]
    public async Task A_detached_head_is_not_listed_as_a_branch()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "a.txt", "a\n", "second");
        await repo.GitAsync("checkout", "-q", "--detach", "HEAD~1");

        var commit = (await LogAsync(repo, 0, 1))[0];

        Assert.DoesNotContain(commit.Refs, r => r.IsHead);
    }

    [Fact]
    public async Task Files_carry_added_and_removed_line_counts_including_renames_and_binaries()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "code.txt", "one\ntwo\nthree\n", "base");
        repo.Write("code.txt", "one\n2\nthree\nfour\n");
        File.WriteAllBytes(Path.Combine(repo.Root, "image.bin"), [0, 1, 2, 0, 255]);
        await repo.GitAsync("mv", "README.md", "GUIDE.md");
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", "mixed");

        var head = (await LogAsync(repo, 0, 1))[0];
        var files = (await _history.GetDetailsAsync(repo.Root, head.Id, repo.Executable)).Files;

        var code = files.Single(f => f.Path == "code.txt");
        Assert.Equal((2, 1), (code.Added, code.Deleted));
        var binary = files.Single(f => f.Path == "image.bin");
        Assert.Equal((null, null), (binary.Added, binary.Deleted));
        var renamed = files.Single(f => f.Path == "GUIDE.md");
        Assert.Equal((0, 0), (renamed.Added, renamed.Deleted));
    }

    [Fact]
    public async Task A_rename_keeps_its_original_path()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("mv", "README.md", "GUIDE.md");
        await repo.GitAsync("commit", "-q", "-m", "rename");

        var head = (await LogAsync(repo, 0, 1))[0];
        var file = Assert.Single((await _history.GetDetailsAsync(repo.Root, head.Id, repo.Executable)).Files);

        Assert.Equal(GitFileState.Renamed, file.State);
        Assert.Equal("README.md", file.OriginalPath);
        Assert.Equal("GUIDE.md", file.Path);
    }

    [Fact]
    public async Task The_root_commit_lists_its_files_and_diffs_against_the_empty_tree()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var root = (await LogAsync(repo))[0];

        var details = await _history.GetDetailsAsync(repo.Root, root.Id, repo.Executable);
        var diff = await _history.GetFileDiffAsync(repo.Root, root.Id, details.Files[0], repo.Executable);

        Assert.Equal("README.md", Assert.Single(details.Files).Path);
        Assert.Equal(GitDiffKind.Text, diff.Kind);
        Assert.Contains("+# readme", diff.Text);
    }

    [Fact]
    public async Task A_merge_commit_is_compared_with_its_first_parent()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("switch", "-q", "-c", "side");
        await CommitAsync(repo, "side.txt", "s\n", "side work");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "main.txt", "m\n", "main work");
        await repo.GitAsync("merge", "-q", "--no-ff", "-m", "merge side", "side");

        var merge = (await LogAsync(repo, 0, 1))[0];
        var details = await _history.GetDetailsAsync(repo.Root, merge.Id, repo.Executable);

        Assert.True(merge.IsMerge);
        Assert.Equal("side.txt", Assert.Single(details.Files).Path);
    }

    [Fact]
    public async Task A_modified_files_diff_shows_the_change_in_that_commit()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "README.md", "# readme\nmore\n", "extend");
        var head = (await LogAsync(repo, 0, 1))[0];
        var details = await _history.GetDetailsAsync(repo.Root, head.Id, repo.Executable);

        var diff = await _history.GetFileDiffAsync(repo.Root, head.Id, details.Files[0], repo.Executable);

        Assert.Contains("+more", diff.Text);
        Assert.DoesNotContain("+# readme", diff.Text);
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("--output=owned.txt")]
    [InlineData("-n1")]
    [InlineData("main; echo hi")]
    [InlineData("")]
    public async Task Anything_that_is_not_a_hex_id_is_refused_before_git_runs(string id)
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);

        await Assert.ThrowsAsync<ArgumentException>(() => _history.GetDetailsAsync(repo.Root, id, repo.Executable));
        Assert.False(repo.Exists("owned.txt"));
    }
}
