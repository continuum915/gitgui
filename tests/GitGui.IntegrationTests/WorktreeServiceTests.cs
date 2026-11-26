using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>List, add, remove and prune against real Git.</summary>
public sealed class WorktreeServiceTests : IDisposable
{
    private readonly GitWorktreeService _service = new(new GitProcessRunner());
    private readonly List<string> _folders = new();
    private TempRepo? _repo;

    public void Dispose()
    {
        _repo?.Dispose();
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

    private async Task<TempRepo> RepoAsync()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await _repo.GitAsync("branch", "feature/limits");
        return _repo;
    }

    private string Sibling(string name)
    {
        var path = _repo!.Root + "." + name;
        _folders.Add(path);
        return path;
    }

    private Task<IReadOnlyList<GitWorktree>> ListAsync() => _service.ListAsync(_repo!.Root, _repo.Executable);

    [Fact]
    public async Task The_list_has_the_main_worktree_first_then_branch_detached_locked_and_missing_ones()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("worktree", "add", "-q", Sibling("limits"), "feature/limits");
        await repo.GitAsync("worktree", "add", "-q", "--detach", Sibling("detached"));
        await repo.GitAsync("worktree", "lock", "--reason", "on a USB drive", Sibling("detached"));
        await repo.GitAsync("worktree", "add", "-q", "-b", "gone", Sibling("gone with space"));
        Directory.Delete(Sibling("gone with space"), recursive: true);

        var list = await ListAsync();

        Assert.Equal(4, list.Count);
        Assert.True(list[0].IsMain);
        Assert.Equal(Path.GetFullPath(repo.Root).TrimEnd('\\'), list[0].Path);
        Assert.Equal("main", list[0].Branch);
        var limits = list.Single(w => w.Branch == "feature/limits");
        Assert.Equal(Sibling("limits"), limits.Path);
        Assert.False(limits.IsMain);
        var detached = list.Single(w => w.Path == Sibling("detached"));
        Assert.True(detached.IsDetached);
        Assert.Equal((true, "on a USB drive"), (detached.IsLocked, detached.LockReason));
        var gone = list.Single(w => w.Branch == "gone");
        Assert.True(gone.IsMissing);
        Assert.Equal(Sibling("gone with space"), gone.Path);
    }

    [Fact]
    public async Task Add_checks_out_an_existing_branch_a_new_branch_or_a_remote_branch()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        _repo = local;
        using var _ = origin;
        await local.GitAsync("branch", "feature/limits");
        await local.GitAsync("push", "-q", "origin", "main:feature/remote");
        await local.GitAsync("fetch", "-q");

        await _service.AddAsync(local.Root, new GitWorktreeAdd(Sibling("limits"), "feature/limits", WorktreeBranchMode.Existing), local.Executable);
        await _service.AddAsync(local.Root, new GitWorktreeAdd(Sibling("new"), "spike", WorktreeBranchMode.New, "main"), local.Executable);
        await _service.AddAsync(local.Root, new GitWorktreeAdd(Sibling("remote"), "feature/remote", WorktreeBranchMode.Track, "origin/feature/remote"), local.Executable);

        var list = await ListAsync();
        Assert.Equal(["main", "feature/limits", "spike", "feature/remote"], list.Select(w => w.Branch));
        var upstream = await new GitProcessRunner().RunAsync(local.Executable.ExecutablePath, Sibling("remote"), ["rev-parse", "--abbrev-ref", "@{upstream}"]);
        Assert.Equal("origin/feature/remote", upstream.StandardOutput.Trim());
    }

    [Fact]
    public async Task Add_refuses_a_branch_another_worktree_has_and_leaves_no_folder()
    {
        var repo = await RepoAsync();

        var error = await Assert.ThrowsAsync<GitCommandException>(() =>
            _service.AddAsync(repo.Root, new GitWorktreeAdd(Sibling("main2"), "main", WorktreeBranchMode.Existing), repo.Executable));

        Assert.True(error.IsRefusal);
        Assert.Equal("main is already checked out in another worktree.", error.Message);
        Assert.False(Directory.Exists(Sibling("main2")));
        Assert.Single(await ListAsync());
    }

    [Fact]
    public async Task Add_refuses_a_folder_that_is_not_empty()
    {
        var repo = await RepoAsync();
        Directory.CreateDirectory(Sibling("busy"));
        File.WriteAllText(Path.Combine(Sibling("busy"), "notes.txt"), "mine");

        var error = await Assert.ThrowsAsync<GitCommandException>(() =>
            _service.AddAsync(repo.Root, new GitWorktreeAdd(Sibling("busy"), "feature/limits", WorktreeBranchMode.Existing), repo.Executable));

        Assert.Equal($"{Sibling("busy")} already exists and is not empty.", error.Message);
        Assert.True(File.Exists(Path.Combine(Sibling("busy"), "notes.txt")));
    }

    [Fact]
    public async Task Remove_refuses_changes_until_forced_and_keeps_the_branch()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("worktree", "add", "-q", Sibling("limits"), "feature/limits");
        File.WriteAllText(Path.Combine(Sibling("limits"), "new.txt"), "untracked");
        File.WriteAllText(Path.Combine(Sibling("limits"), "README.md"), "changed");

        Assert.Equal(new GitChangeCount(1, 1), await _service.ChangeCountAsync(Sibling("limits"), repo.Executable));
        var error = await Assert.ThrowsAsync<GitCommandException>(() =>
            _service.RemoveAsync(repo.Root, Sibling("limits"), WorktreeRemoveForce.None, repo.Executable));
        Assert.True(error.IsRefusal);
        Assert.Contains("uncommitted or untracked files", error.Message);
        Assert.True(Directory.Exists(Sibling("limits")));

        await _service.RemoveAsync(repo.Root, Sibling("limits"), WorktreeRemoveForce.Changes, repo.Executable);

        Assert.False(Directory.Exists(Sibling("limits")));
        Assert.Single(await ListAsync());
        Assert.Contains("feature/limits", await repo.GitAsync("branch", "--list", "feature/limits"));
    }

    [Fact]
    public async Task A_locked_worktree_needs_the_strongest_force()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("worktree", "add", "-q", Sibling("limits"), "feature/limits");
        await repo.GitAsync("worktree", "lock", Sibling("limits"));

        var error = await Assert.ThrowsAsync<GitCommandException>(() =>
            _service.RemoveAsync(repo.Root, Sibling("limits"), WorktreeRemoveForce.Changes, repo.Executable));
        Assert.Contains("is locked", error.Message);

        await _service.RemoveAsync(repo.Root, Sibling("limits"), WorktreeRemoveForce.Locked, repo.Executable);
        Assert.Single(await ListAsync());
    }

    [Fact]
    public async Task A_missing_worktree_is_removed_plainly_or_pruned()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("worktree", "add", "-q", Sibling("a"), "feature/limits");
        await repo.GitAsync("worktree", "add", "-q", "-b", "b", Sibling("b"));
        Directory.Delete(Sibling("a"), recursive: true);
        Directory.Delete(Sibling("b"), recursive: true);

        await _service.RemoveAsync(repo.Root, Sibling("a"), WorktreeRemoveForce.None, repo.Executable);
        Assert.Equal(2, (await ListAsync()).Count);

        await _service.PruneAsync(repo.Root, repo.Executable);
        Assert.Single(await ListAsync());
    }

    [Fact]
    public async Task Listing_from_another_worktree_gives_the_same_clone()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("worktree", "add", "-q", Sibling("limits"), "feature/limits");

        var fromOther = await _service.ListAsync(Sibling("limits"), repo.Executable);

        Assert.True(fromOther[0].IsMain);
        Assert.Equal(Path.GetFullPath(repo.Root).TrimEnd('\\'), fromOther[0].Path);
    }
}
