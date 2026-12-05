using GitGui.Application.Diff;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>
/// Settings → Diffs → Ignore whitespace against real Git: every service that reads a diff for display leaves out
/// whitespace-only changes while the shared option is on, and shows them again when it is off.
/// </summary>
public sealed class WhitespaceDiffTests
{
    private const string Before = "int a = 1;\nint b = 2;\n";
    private const string Indented = "    int a = 1;\nint b = 2;\n";
    private const string Edited = "    int a = 1;\nint b = 3;\n";

    [Fact]
    public async Task The_working_tree_diff_hides_whitespace_only_lines_while_the_option_is_on()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, Before);
        repo.Write("f.cs", Edited);
        var whitespace = new DiffWhitespace();
        var service = new GitDiffService(new GitProcessRunner(), whitespace);
        var target = new GitDiffTarget("f.cs", null, GitDiffSide.WorkingTree);

        var full = await service.GetDiffAsync(repo.Root, target, repo.Executable);
        whitespace.Ignore = true;
        var ignoring = await service.GetDiffAsync(repo.Root, target, repo.Executable);

        Assert.Contains("+    int a = 1;", full.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("+    int a = 1;", ignoring.Text, StringComparison.Ordinal);
        Assert.Contains("+int b = 3;", ignoring.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_whitespace_only_edit_has_no_hunks_while_the_option_is_on()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, Before);
        repo.Write("f.cs", Indented);
        var service = new GitDiffService(new GitProcessRunner(), new DiffWhitespace { Ignore = true });

        var diff = await service.GetDiffAsync(repo.Root, new GitDiffTarget("f.cs", null, GitDiffSide.WorkingTree), repo.Executable);

        Assert.DoesNotContain("@@", diff.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_commit_diff_hides_whitespace_only_lines_while_the_option_is_on()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, Before);
        await CommitAsync(repo, Edited);
        var head = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        var whitespace = new DiffWhitespace();
        var service = new GitHistoryService(new GitProcessRunner(), whitespace);
        var file = new GitCommitFile("f.cs", null, GitFileState.Modified);

        var full = await service.GetFileDiffAsync(repo.Root, head, file, repo.Executable);
        whitespace.Ignore = true;
        var ignoring = await service.GetFileDiffAsync(repo.Root, head, file, repo.Executable);

        Assert.Contains("+    int a = 1;", full.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("+    int a = 1;", ignoring.Text, StringComparison.Ordinal);
        Assert.Contains("+int b = 3;", ignoring.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_compare_diff_hides_whitespace_only_lines_while_the_option_is_on()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await CommitAsync(repo, Before);
        var from = (await repo.GitAsync("rev-parse", "HEAD^{tree}")).Trim();
        await CommitAsync(repo, Edited);
        var to = (await repo.GitAsync("rev-parse", "HEAD^{tree}")).Trim();
        var service = new GitCompareService(new GitProcessRunner(), new DiffWhitespace { Ignore = true });

        var diff = await service.FileDiffAsync(repo.Root, from, to, new GitCommitFile("f.cs", null, GitFileState.Modified), repo.Executable);

        Assert.DoesNotContain("+    int a = 1;", diff.Text, StringComparison.Ordinal);
        Assert.Contains("+int b = 3;", diff.Text, StringComparison.Ordinal);
    }

    private static async Task CommitAsync(TempRepo repo, string content)
    {
        repo.Write("f.cs", content);
        await repo.GitAsync("add", "f.cs");
        await repo.GitAsync("commit", "-q", "-m", "edit f");
    }
}
