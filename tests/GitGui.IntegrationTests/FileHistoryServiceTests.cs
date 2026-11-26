using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>One file's history, its uncommitted change and the tracked files, against real Git.</summary>
public sealed class FileHistoryServiceTests
{
    private readonly GitFileHistoryService _files = new(new GitProcessRunner());

    private static async Task CommitAsync(TempRepo repo, string file, string content, string message)
    {
        repo.Write(file, content);
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    private static async Task<string> HeadAsync(TempRepo repo) => (await repo.GitAsync("rev-parse", "HEAD")).Trim();

    private Task<FileHistoryPage> LogAsync(TempRepo repo, string path, FileHistoryStart? start = null, int take = 1000) =>
        _files.LogAsync(repo.Root, start ?? FileHistoryStart.Head, path, take, repo.Executable);

    [Fact]
    public async Task Each_row_carries_the_files_path_at_that_commit_through_renames_and_a_move_into_a_folder_with_spaces()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "a.txt", "one\ntwo\n", "add a");
        await CommitAsync(repo, "a.txt", "one\ntwo\nthree\n", "edit a");
        await CommitAsync(repo, "other.txt", "x\n", "unrelated");
        await repo.GitAsync("mv", "a.txt", "b.txt");
        await repo.GitAsync("commit", "-q", "-m", "rename to b");
        Directory.CreateDirectory(Path.Combine(repo.Root, "dir"));
        await repo.GitAsync("mv", "b.txt", "dir/c d.txt");
        await repo.GitAsync("commit", "-q", "-m", "move into dir");

        var page = await LogAsync(repo, "dir/c d.txt");

        Assert.False(page.HasMore);
        Assert.Equal(["move into dir", "rename to b", "edit a", "add a"], page.Revisions.Select(r => r.Commit.Subject));
        Assert.Equal(new GitCommitFile("dir/c d.txt", "b.txt", GitFileState.Renamed), page.Revisions[0].File);
        Assert.Equal(new GitCommitFile("b.txt", "a.txt", GitFileState.Renamed), page.Revisions[1].File);
        Assert.Equal(new GitCommitFile("a.txt", null, GitFileState.Modified), page.Revisions[2].File);
        Assert.Equal(new GitCommitFile("a.txt", null, GitFileState.Added), page.Revisions[3].File);
        Assert.Contains(page.Revisions[0].Commit.Refs, r => r.Name == "main" && r.IsHead);
    }

    [Fact]
    public async Task A_clean_merge_and_an_evil_merge_are_each_listed_once_with_the_side_commits()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "f.txt", "1\n2\n3\n4\n5\n", "add f");
        await repo.GitAsync("switch", "-q", "-c", "side");
        await CommitAsync(repo, "f.txt", "1\n2\n3\n4\nside\n", "side edit");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "g.txt", "g\n", "main other");
        await repo.GitAsync("merge", "-q", "--no-ff", "-m", "clean merge", "side");

        await repo.GitAsync("switch", "-q", "-c", "side2");
        await CommitAsync(repo, "h.txt", "h\n", "side2 other");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "f.txt", "main\n2\n3\n4\nside\n", "main edit");
        await repo.GitAsync("merge", "-q", "--no-ff", "--no-commit", "side2");
        repo.Write("f.txt", "main\n2\nevil\n4\nside\n");
        await repo.GitAsync("add", "f.txt");
        await repo.GitAsync("commit", "-q", "-m", "evil merge");

        var subjects = (await LogAsync(repo, "f.txt")).Revisions.Select(r => r.Commit.Subject).ToArray();

        // Commits made in the same second may list in either order across the two branches, so compare as a set.
        Assert.Equal(["add f", "clean merge", "evil merge", "main edit", "side edit"], subjects.Order(StringComparer.Ordinal));
        Assert.Equal("evil merge", subjects[0]);
    }

    [Fact]
    public async Task A_side_branch_commit_editing_the_old_path_is_listed_under_that_path()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "old.txt", "1\n2\n3\n4\n5\n6\n", "add old");
        await repo.GitAsync("switch", "-q", "-c", "side");
        await CommitAsync(repo, "old.txt", "1\n2\n3\n4\n5\nside\n", "side edits old path");
        await repo.GitAsync("switch", "-q", "main");
        await repo.GitAsync("mv", "old.txt", "new.txt");
        await repo.GitAsync("commit", "-q", "-m", "rename");
        await repo.GitAsync("merge", "-q", "--no-ff", "-m", "merge side", "side");

        var revisions = (await LogAsync(repo, "new.txt")).Revisions;

        var side = Assert.Single(revisions, r => r.Commit.Subject == "side edits old path");
        Assert.Equal(new GitCommitFile("old.txt", null, GitFileState.Modified), side.File);
        Assert.Single(revisions, r => r.Commit.Subject == "merge side");
    }

    [Fact]
    public async Task A_file_deleted_at_head_has_a_history_from_an_older_start()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "gone.txt", "x\n", "add gone");
        await CommitAsync(repo, "gone.txt", "y\n", "edit gone");
        var before = await HeadAsync(repo);
        await repo.GitAsync("rm", "-q", "gone.txt");
        await repo.GitAsync("commit", "-q", "-m", "delete gone");

        var old = await LogAsync(repo, "gone.txt", FileHistoryStart.At(before));
        var fromHead = await LogAsync(repo, "gone.txt");

        Assert.Equal(["edit gone", "add gone"], old.Revisions.Select(r => r.Commit.Subject));
        Assert.Equal(GitFileState.Deleted, fromHead.Revisions[0].File.State);
    }

    [Fact]
    public async Task Non_ascii_paths_come_through_unquoted()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "café ☕/ü b.txt", "x\n", "add");

        var revision = Assert.Single((await LogAsync(repo, "café ☕/ü b.txt")).Revisions);
        var tracked = await _files.TrackedFilesAsync(repo.Root, repo.Executable);

        Assert.Equal("café ☕/ü b.txt", revision.File.Path);
        Assert.Equal(["README.md", "café ☕/ü b.txt"], tracked);
    }

    [Fact]
    public async Task An_unborn_branch_has_an_empty_history_and_no_uncommitted_row()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("a.txt", "x\n");
        await repo.GitAsync("add", "a.txt");

        Assert.Same(FileHistoryPage.Empty, await LogAsync(repo, "a.txt"));
        Assert.Null(await _files.UncommittedAsync(repo.Root, "a.txt", repo.Executable));
    }

    [Fact]
    public async Task Reaching_take_sets_has_more_and_a_larger_read_lists_the_rest()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        for (var i = 1; i <= 5; i++)
        {
            await CommitAsync(repo, "f.txt", $"{i}\n", $"change {i}");
        }

        var first = await LogAsync(repo, "f.txt", take: 3);
        var all = await LogAsync(repo, "f.txt", take: 6);
        var exact = await LogAsync(repo, "f.txt", take: 5);

        Assert.True(first.HasMore);
        Assert.Equal(["change 5", "change 4", "change 3"], first.Revisions.Select(r => r.Commit.Subject));
        Assert.False(all.HasMore);
        Assert.Equal(5, all.Revisions.Count);
        Assert.False(exact.HasMore);
    }

    [Fact]
    public async Task The_uncommitted_diff_shows_staged_and_unstaged_edits_together_with_counts()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, "f.txt", "1\n2\n3\n", "add f");
        repo.Write("f.txt", "1\nstaged\n3\n");
        await repo.GitAsync("add", "f.txt");
        repo.Write("f.txt", "1\nstaged\n3\nunstaged\n");

        var diff = await new GitDiffService(new GitProcessRunner()).GetDiffAsync(
            repo.Root, new GitDiffTarget("f.txt", null, GitDiffSide.Uncommitted), repo.Executable);
        var file = await _files.UncommittedAsync(repo.Root, "f.txt", repo.Executable);

        Assert.Equal(GitDiffKind.Text, diff.Kind);
        Assert.Contains("+staged", diff.Text, StringComparison.Ordinal);
        Assert.Contains("+unstaged", diff.Text, StringComparison.Ordinal);
        Assert.Contains("-2", diff.Text, StringComparison.Ordinal);
        Assert.Equal(GitFileState.Modified, file!.State);
        Assert.Equal((2, 1), (file.Added, file.Deleted));
        Assert.Null(await _files.UncommittedAsync(repo.Root, "README.md", repo.Executable));
    }

    [Fact]
    public async Task A_binary_uncommitted_change_has_no_counts()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await File.WriteAllBytesAsync(Path.Combine(repo.Root, "b.bin"), [0, 1, 2]);
        await repo.GitAsync("add", "b.bin");
        await repo.GitAsync("commit", "-q", "-m", "bin");
        await File.WriteAllBytesAsync(Path.Combine(repo.Root, "b.bin"), [0, 1, 3]);

        var file = await _files.UncommittedAsync(repo.Root, "b.bin", repo.Executable);

        Assert.Equal(GitFileState.Modified, file!.State);
        Assert.Null(file.Added);
        Assert.Null(file.Deleted);
    }
}
