using GitGui.Application.Changes;
using GitGui.Application.Operations;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Discard through the real stack: the file is restored and the discarded text stays recoverable.</summary>
public sealed class DiscardScenarioTests
{
    private static async Task<OperationOutcome> DiscardAsync(RealStack stack, string path)
    {
        var current = stack.Sessions.Current!;
        return await stack.Discards.DiscardAsync(new DiscardRequest(current.Session.Id, current.Revision, path));
    }

    [Fact]
    public async Task Discard_restores_the_file_and_a_backup_can_bring_the_edit_back()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("README.md", "my precious edit\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await DiscardAsync(stack, "README.md");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("# readme\n", repo.Read("README.md"));
        Assert.Empty(stack.Sessions.Current!.Status.Files);

        var list = await repo.GitAsync("stash", "list");
        Assert.Contains("GitGui backup", list);
        await repo.GitAsync("stash", "apply", "stash@{0}");
        Assert.Equal("my precious edit\n", repo.Read("README.md"));
    }

    [Fact]
    public async Task Discard_recreates_a_deleted_file()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        File.Delete(Path.Combine(repo.Root, "README.md"));
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await DiscardAsync(stack, "README.md");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("# readme\n", repo.Read("README.md"));
    }

    [Fact]
    public async Task Discard_keeps_what_is_staged_and_leaves_other_files_alone()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("other.txt", "other\n");
        await repo.GitAsync("add", "other.txt");
        await repo.GitAsync("commit", "-q", "-m", "other");
        repo.Write("README.md", "staged edit\n");
        await repo.GitAsync("add", "README.md");
        repo.Write("README.md", "staged edit\nplus unstaged\n");
        repo.Write("other.txt", "other changed\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await DiscardAsync(stack, "README.md");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("staged edit\n", repo.Read("README.md"));
        Assert.Equal("other changed\n", repo.Read("other.txt"));
        Assert.Contains("README.md", await repo.GitAsync("diff", "--cached", "--name-only"));
    }

    [Fact]
    public async Task Discard_refuses_an_untracked_file_and_touches_nothing()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("new.txt", "brand new\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await DiscardAsync(stack, "new.txt");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("brand new\n", repo.Read("new.txt"));
        Assert.Equal(string.Empty, (await repo.GitAsync("stash", "list")).Trim());
    }

    [Fact]
    public async Task Discard_before_the_first_commit_is_refused_without_losing_anything()
    {
        using var repo = await TempRepo.CreateAsync();
        repo.Write("a.txt", "one\n");
        await repo.GitAsync("add", "a.txt");
        repo.Write("a.txt", "one\ntwo\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await DiscardAsync(stack, "a.txt");

        Assert.False(outcome.IsSuccess);
        Assert.Equal("one\ntwo\n", repo.Read("a.txt"));
    }

    [Fact]
    public async Task Discarding_several_files_restores_each_with_one_backup_and_leaves_the_rest()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("a.txt", "a\n");
        repo.Write("b.txt", "b\n");
        await repo.GitAsync("add", "a.txt", "b.txt");
        await repo.GitAsync("commit", "-q", "-m", "files");
        repo.Write("README.md", "edit\n");
        repo.Write("a.txt", "a changed\n");
        repo.Write("b.txt", "b kept\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var current = stack.Sessions.Current!;

        var outcome = await stack.Discards.DiscardAsync(new DiscardRequest(current.Session.Id, current.Revision, ["README.md", "a.txt"]));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(("# readme\n", "a\n", "b kept\n"), (repo.Read("README.md"), repo.Read("a.txt"), repo.Read("b.txt")));
        Assert.Single((await repo.GitAsync("stash", "list")).Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
