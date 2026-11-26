using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Blame of a commit's file and of the working file, against real Git.</summary>
public sealed class BlameServiceTests
{
    private readonly GitBlameService _blame = new(new GitProcessRunner());

    private static async Task<string> CommitAsync(TempRepo repo, string file, string content, string message)
    {
        repo.Write(file, content);
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", message);
        return (await repo.GitAsync("rev-parse", "HEAD")).Trim();
    }

    private Task<BlameFile> BlameAsync(TempRepo repo, string? revision, string path, bool ignoreWhitespace = false) =>
        _blame.BlameAsync(repo.Root, revision, path, ignoreWhitespace, repo.Executable);

    private static string[] Subjects(BlameFile blame) => blame.Lines.Select(l => blame.Commits[l.CommitId].Summary).ToArray();

    [Fact]
    public async Task Blame_at_a_commit_attributes_each_line_and_marks_the_root_as_boundary()
    {
        using var repo = await TempRepo.CreateAsync();
        var first = await CommitAsync(repo, "f.txt", "a\nb\nc\n", "first");
        var second = await CommitAsync(repo, "f.txt", "a\nB\nc\nd\n", "second");
        await CommitAsync(repo, "f.txt", "a\nB\nc\nd\nlater\n", "third");

        var blame = await BlameAsync(repo, second, "f.txt");

        Assert.Equal(BlameFileKind.Text, blame.Kind);
        Assert.Equal("a\nB\nc\nd", blame.Text);
        Assert.Equal(["first", "second", "first", "second"], Subjects(blame));
        Assert.True(blame.Commits[first].IsBoundary);
        Assert.Equal((first, "f.txt"), (blame.Commits[second].PreviousId, blame.Commits[second].PreviousPath));
        Assert.Equal(3, blame.Lines[2].OriginalNumber);
    }

    [Fact]
    public async Task The_working_file_shows_uncommitted_lines()
    {
        using var repo = await TempRepo.CreateAsync();
        await CommitAsync(repo, "f.txt", "a\nb\n", "first");
        repo.Write("f.txt", "a\nnew\nb\n");

        var blame = await BlameAsync(repo, null, "f.txt");

        Assert.Equal(3, blame.Lines.Count);
        Assert.True(blame.Commits[blame.Lines[1].CommitId].IsUncommitted);
        Assert.False(blame.Commits[blame.Lines[0].CommitId].IsUncommitted);
    }

    [Fact]
    public async Task With_autocrlf_a_crlf_working_file_marks_only_the_new_line()
    {
        using var repo = await TempRepo.CreateAsync();
        await repo.GitAsync("config", "core.autocrlf", "true");
        await CommitAsync(repo, "f.txt", "a\r\nb\r\n", "first");
        repo.Write("f.txt", "a\r\nb\r\nc\r\n");

        var blame = await BlameAsync(repo, null, "f.txt");

        Assert.Equal("a\nb\nc", blame.Text);
        Assert.Equal([false, false, true], blame.Lines.Select(l => blame.Commits[l.CommitId].IsUncommitted));
    }

    [Fact]
    public async Task Ignore_whitespace_keeps_a_reindented_line_on_its_older_commit()
    {
        using var repo = await TempRepo.CreateAsync();
        await CommitAsync(repo, "f.txt", "if (x)\ncall();\n", "first");
        await CommitAsync(repo, "f.txt", "if (x)\n    call();\n", "indent");

        Assert.Equal(["first", "indent"], Subjects(await BlameAsync(repo, null, "f.txt")));
        Assert.Equal(["first", "first"], Subjects(await BlameAsync(repo, null, "f.txt", ignoreWhitespace: true)));
    }

    [Fact]
    public async Task A_rename_is_followed_and_previous_blames_the_parent_at_the_old_path()
    {
        using var repo = await TempRepo.CreateAsync();
        var first = await CommitAsync(repo, "old name.txt", "1\n2\n3\n4\n5\n", "first");
        await repo.GitAsync("mv", "old name.txt", "new.txt");
        await repo.GitAsync("commit", "-q", "-m", "rename");
        var edit = await CommitAsync(repo, "new.txt", "1\n2\nthree\n4\n5\n", "edit");

        var blame = await BlameAsync(repo, edit, "new.txt");
        var firstCommit = blame.Commits[first];
        var editCommit = blame.Commits[edit];
        var parent = await BlameAsync(repo, editCommit.PreviousId, editCommit.PreviousPath!);

        Assert.Equal("old name.txt", firstCommit.Path);
        Assert.Equal("new.txt", editCommit.Path);
        Assert.Equal("1\n2\n3\n4\n5", parent.Text);
        Assert.Equal(["first", "first", "first", "first", "first"], Subjects(parent));
    }

    [Fact]
    public async Task A_binary_file_is_not_blamed()
    {
        using var repo = await TempRepo.CreateAsync();
        await File.WriteAllBytesAsync(Path.Combine(repo.Root, "b.bin"), [65, 0, 66, 10]);
        await repo.GitAsync("add", "b.bin");
        await repo.GitAsync("commit", "-q", "-m", "bin");
        var head = (await repo.GitAsync("rev-parse", "HEAD")).Trim();

        Assert.Same(BlameFile.Binary, await BlameAsync(repo, head, "b.bin"));
        Assert.Same(BlameFile.Binary, await BlameAsync(repo, null, "b.bin"));
    }

    [Fact]
    public async Task A_file_over_the_line_cap_is_too_large_with_its_line_count()
    {
        using var repo = await TempRepo.CreateAsync();
        var head = await CommitAsync(repo, "big.txt", string.Concat(Enumerable.Repeat("x\n", 20_001)), "big");

        var atCommit = await BlameAsync(repo, head, "big.txt");
        var working = await BlameAsync(repo, null, "big.txt");

        Assert.Equal(BlameFileKind.TooLarge, atCommit.Kind);
        Assert.Equal(20_001, atCommit.LineCount);
        Assert.Equal(20_001, working.LineCount);
    }

    [Fact]
    public async Task A_deleted_and_an_untracked_path_are_missing()
    {
        using var repo = await TempRepo.CreateAsync();
        var first = await CommitAsync(repo, "gone.txt", "x\n", "first");
        await repo.GitAsync("rm", "-q", "gone.txt");
        await repo.GitAsync("commit", "-q", "-m", "delete");
        var head = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        repo.Write("untracked.txt", "u\n");

        Assert.Same(BlameFile.Missing, await BlameAsync(repo, head, "gone.txt"));
        Assert.Same(BlameFile.Missing, await BlameAsync(repo, null, "gone.txt"));
        Assert.Same(BlameFile.Missing, await BlameAsync(repo, null, "untracked.txt"));
        Assert.Equal(BlameFileKind.Text, (await BlameAsync(repo, first, "gone.txt")).Kind);
    }

    [Fact]
    public async Task A_configured_ignore_revs_file_that_does_not_exist_is_a_failure_with_gits_output()
    {
        using var repo = await TempRepo.CreateAsync();
        await CommitAsync(repo, "f.txt", "x\n", "first");
        await repo.GitAsync("config", "blame.ignoreRevsFile", "missing-file");

        var failure = await Assert.ThrowsAsync<GitCommandException>(() => BlameAsync(repo, null, "f.txt"));

        Assert.Equal("Git could not blame this file.", failure.Message);
        Assert.Contains("could not open object name list", failure.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revision_expressions_never_reach_git() =>
        await Assert.ThrowsAsync<ArgumentException>(() => _blame.BlameAsync(Path.GetTempPath(), "HEAD^", "f.txt", false, new GitExecutableInfo("git", "2", GitExecutableSourceKind.SystemDiscovered)));
}
