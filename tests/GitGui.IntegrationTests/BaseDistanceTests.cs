using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Finding the base and counting each worktree branch against it, against real Git, on both counting paths.</summary>
public sealed class BaseDistanceTests : IDisposable
{
    private readonly GitWorktreeService _service = new(new GitProcessRunner());
    private readonly List<TempRepo> _repos = new();

    public void Dispose()
    {
        foreach (var repo in _repos)
        {
            repo.Dispose();
        }
    }

    // An executable that claims Git 2.40, so the per-branch rev-list path runs.
    private static GitExecutableInfo Old(TempRepo repo) => repo.Executable with { Version = "2.40.0" };

    private async Task<TempRepo> WithOriginAsync()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repos.Add(local);
        _repos.Add(origin);
        return local;
    }

    private static async Task CommitsAsync(TempRepo repo, string prefix, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await repo.GitAsync("commit", "-q", "--allow-empty", "-m", $"{prefix} {i}");
        }
    }

    /// <summary>
    /// main, then: merged (in origin/main), ahead (3 of its own), diverged (2 of its own, origin/main 1 newer). origin/main is
    /// pushed after merged and diverged branched off, so diverged lacks one commit of it.
    /// </summary>
    private async Task<TempRepo> ArrangeAsync()
    {
        var repo = await WithOriginAsync();
        await repo.GitAsync("branch", "merged");
        await repo.GitAsync("branch", "diverged");
        await repo.GitAsync("switch", "-q", "-c", "ahead");
        await CommitsAsync(repo, "ahead", 3);
        await repo.GitAsync("switch", "-q", "diverged");
        await CommitsAsync(repo, "diverged", 2);
        await repo.GitAsync("switch", "-q", "main");
        await CommitsAsync(repo, "main", 1);
        await repo.GitAsync("push", "-q", "origin", "main");
        await repo.GitAsync("remote", "set-head", "origin", "main");
        await repo.GitAsync("branch", "-f", "merged", "main");
        return repo;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Each_branch_is_counted_against_origins_default_branch(bool oldGit)
    {
        var repo = await ArrangeAsync();
        var executable = oldGit ? Old(repo) : repo.Executable;

        var found = await _service.BaseDistancesAsync(repo.Root, "main", ["merged", "ahead", "diverged", "no-such-branch"], executable);

        Assert.NotNull(found);
        Assert.Equal(new GitBase("refs/remotes/origin/main", "origin/main", "main"), found.Base);
        Assert.Equal(new GitBaseDistance(0, 0), found.Branches["merged"]);
        Assert.Equal(new GitBaseDistance(3, 1), found.Branches["ahead"]);
        Assert.Equal(new GitBaseDistance(2, 1), found.Branches["diverged"]);
        Assert.False(found.Branches.ContainsKey("no-such-branch"));
        Assert.False(found.Branches.ContainsKey("main"));
    }

    [Fact]
    public async Task Without_origin_HEAD_the_remote_the_main_branch_tracks_names_the_base()
    {
        var repo = await WithOriginAsync();
        await repo.GitAsync("remote", "rename", "origin", "team");
        await repo.GitAsync("remote", "set-head", "team", "main");
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitsAsync(repo, "feature", 2);

        var found = await _service.BaseDistancesAsync(repo.Root, "main", ["feature"], repo.Executable);

        Assert.Equal(new GitBase("refs/remotes/team/main", "team/main", "main"), found?.Base);
        Assert.Equal(new GitBaseDistance(2, 0), found!.Branches["feature"]);
    }

    [Fact]
    public async Task Without_a_remote_a_local_main_is_the_base()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitsAsync(repo, "feature", 1);

        var found = await _service.BaseDistancesAsync(repo.Root, "main", ["feature"], Old(repo));

        Assert.Equal(new GitBase("refs/heads/main", "main", "main"), found?.Base);
        Assert.False(found!.Base.IsRemote);
        Assert.Equal(new GitBaseDistance(1, 0), found.Branches["feature"]);
    }

    [Fact]
    public async Task With_no_remote_and_no_main_or_master_there_is_no_base()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        await repo.GitAsync("branch", "-m", "trunk");

        Assert.Null(await _service.BaseDistancesAsync(repo.Root, "trunk", ["trunk"], repo.Executable));
    }

    [Fact]
    public async Task A_branch_name_that_looks_like_an_option_is_never_passed_to_Git()
    {
        var repo = await ArrangeAsync();

        var found = await _service.BaseDistancesAsync(repo.Root, "--exec=x", ["--output=x", "ahead"], Old(repo));

        Assert.Equal(["ahead"], found!.Branches.Keys);
    }
}
