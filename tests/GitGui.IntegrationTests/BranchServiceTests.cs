using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Branch listing against real repositories.</summary>
public sealed class BranchServiceTests
{
    private readonly GitBranchService _branches = new(new GitProcessRunner());

    private Task<IReadOnlyList<GitBranch>> ListAsync(TempRepo repo, string? root = null) =>
        _branches.ListAsync(root ?? repo.Root, repo.Executable);

    [Fact]
    public async Task The_current_branch_is_marked_and_has_its_tip()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "other");

        var list = await ListAsync(repo);

        Assert.Equal(["main", "other"], list.Select(b => b.Name));
        var main = list[0];
        Assert.True(main.IsCurrent);
        Assert.False(list[1].IsCurrent);
        Assert.Equal("initial", main.TipSubject);
        Assert.Equal((await repo.GitAsync("rev-parse", "HEAD")).Trim(), main.TipId);
        Assert.Equal("refs/heads/main", main.FullRef);
        Assert.False(main.IsRemote);
        Assert.Null(main.Upstream);
        Assert.Null(main.WorktreePath);
    }

    [Fact]
    public async Task An_unborn_branch_lists_nothing()
    {
        using var repo = await TempRepo.CreateAsync();

        Assert.Empty(await ListAsync(repo));
    }

    [Fact]
    public async Task A_detached_head_marks_no_branch_current()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("checkout", "-q", "--detach");

        var list = await ListAsync(repo);

        Assert.Equal("main", Assert.Single(list).Name);
        Assert.DoesNotContain(list, b => b.IsCurrent);
    }

    [Fact]
    public async Task Names_with_slashes_and_non_ascii_letters_survive()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "feature/ünï-ß");

        var list = await ListAsync(repo);

        Assert.Contains(list, b => b.Name == "feature/ünï-ß");
    }

    [Fact]
    public async Task Upstream_ahead_and_behind_and_remote_branches_are_reported()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _ = local;
        using var __ = origin;
        using var other = await TempRepo.CloneAsync(origin);
        other.Write("remote.txt", "r\n");
        await other.GitAsync("add", "-A");
        await other.GitAsync("commit", "-q", "-m", "remote work");
        await other.GitAsync("push", "-q", "origin", "main");
        local.Write("local.txt", "l\n");
        await local.GitAsync("add", "-A");
        await local.GitAsync("commit", "-q", "-m", "local work");
        await local.GitAsync("fetch", "-q");

        var list = await ListAsync(local);

        var main = list.Single(b => b.Name == "main");
        Assert.Equal("origin/main", main.Upstream);
        Assert.Equal(1, main.Ahead);
        Assert.Equal(1, main.Behind);
        Assert.False(main.UpstreamGone);
        var remote = Assert.Single(list, b => b.IsRemote);
        Assert.Equal("origin/main", remote.Name);
        Assert.Equal("origin", remote.Remote);
        Assert.Equal("main", remote.ShortName);
        Assert.Null(main.Remote);
        Assert.Equal("main", main.ShortName);
        Assert.Equal("remote work", remote.TipSubject);
        Assert.DoesNotContain(list, b => b.Name.EndsWith("/HEAD"));
        Assert.Equal(list.Last(), remote);
    }

    [Fact]
    public async Task A_deleted_upstream_is_reported_as_gone()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _ = local;
        using var __ = origin;
        await local.GitAsync("branch", "topic");
        await local.GitAsync("push", "-q", "-u", "origin", "topic");
        await local.GitAsync("push", "-q", "origin", "--delete", "topic");
        await local.GitAsync("fetch", "-q", "--prune");

        var topic = (await ListAsync(local)).Single(b => b.Name == "topic");

        Assert.True(topic.UpstreamGone);
        Assert.Equal(0, topic.Ahead);
    }

    [Fact]
    public async Task A_branch_checked_out_in_another_worktree_carries_that_path_and_the_current_one_does_not()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var linked = Path.Combine(Path.GetTempPath(), $"gitgui-it-wt-{Guid.NewGuid():N}");
        await repo.GitAsync("worktree", "add", "-q", "-b", "elsewhere", linked);
        try
        {
            var fromMain = await ListAsync(repo);
            var fromLinked = await ListAsync(repo, linked);

            var elsewhere = fromMain.Single(b => b.Name == "elsewhere");
            Assert.Equal(Path.GetFullPath(linked), Path.GetFullPath(elsewhere.WorktreePath!));
            Assert.Null(fromMain.Single(b => b.Name == "main").WorktreePath);
            Assert.True(fromLinked.Single(b => b.Name == "elsewhere").IsCurrent);
            Assert.Null(fromLinked.Single(b => b.Name == "elsewhere").WorktreePath);
            Assert.Equal(Path.GetFullPath(repo.Root), Path.GetFullPath(fromLinked.Single(b => b.Name == "main").WorktreePath!));
        }
        finally
        {
            await repo.TryGitAsync("worktree", "remove", "--force", linked);
        }
    }
}
