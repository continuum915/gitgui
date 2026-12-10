using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>An in-memory worktree list. Adding one registers its folder with <see cref="FakeGit"/>, so it can be opened.</summary>
internal sealed class FakeWorktrees(FakeGit git) : IGitWorktreeService
{
    public List<GitWorktree> Worktrees { get; } = new();

    public Dictionary<string, GitChangeCount> Counts { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<GitWorktreeAdd> AddCalls { get; } = new();

    public List<(string Path, WorktreeRemoveForce Force)> RemoveCalls { get; } = new();

    public int PruneCalls { get; private set; }

    public int ListCalls { get; private set; }

    public Exception? Failure { get; set; }

    public Func<CancellationToken, Task>? ListHook { get; set; }

    public static GitWorktree Make(string path, string? branch, bool main = false, bool locked = false, bool missing = false, string? lockReason = null) =>
        new(path, "1234567890abcdef1234567890abcdef12345678", branch) { IsMain = main, IsLocked = locked, LockReason = lockReason, IsMissing = missing };

    /// <summary>A main worktree at <paramref name="root"/> on <paramref name="branch"/>, plus <paramref name="others"/>.</summary>
    public void Arrange(string root, string branch, params GitWorktree[] others)
    {
        Worktrees.Clear();
        Worktrees.Add(Make(root, branch, main: true));
        Worktrees.AddRange(others);
    }

    public async Task<IReadOnlyList<GitWorktree>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ListCalls++;
        if (ListHook is not null)
        {
            await ListHook(cancellationToken);
        }

        // A path of this clone lists this clone; another clone's path lists that clone (or just itself).
        if (Worktrees.Count == 0 || Worktrees.Any(worktree => string.Equals(worktree.Path, repositoryPath, StringComparison.OrdinalIgnoreCase)))
        {
            return Worktrees.ToArray();
        }

        return OtherClones.FirstOrDefault(clone => clone.Any(worktree => string.Equals(worktree.Path, repositoryPath, StringComparison.OrdinalIgnoreCase)))?.ToArray()
            ?? [Make(repositoryPath, "main", main: true)];
    }

    /// <summary>Worktree lists of other clones, for grouping recent repositories by clone.</summary>
    public List<GitWorktree[]> OtherClones { get; } = new();

    public Task AddAsync(string repositoryPath, GitWorktreeAdd add, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        AddCalls.Add(add);
        if (Failure is not null)
        {
            throw Failure;
        }

        Worktrees.Add(Make(add.Path, add.Branch));
        git.AddRepository(add.Path, Harness.Status() with { Branch = new GitRepositoryBranchStatus(add.Branch, null, 0, 0) });
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string repositoryPath, string worktreePath, WorktreeRemoveForce force, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RemoveCalls.Add((worktreePath, force));
        if (Failure is not null)
        {
            throw Failure;
        }

        Worktrees.RemoveAll(worktree => string.Equals(worktree.Path, worktreePath, StringComparison.OrdinalIgnoreCase));
        return Task.CompletedTask;
    }

    public Task PruneAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        PruneCalls++;
        Worktrees.RemoveAll(worktree => worktree is { IsMissing: true, IsLocked: false });
        return Task.CompletedTask;
    }

    /// <summary>What <see cref="BaseDistancesAsync"/> returns; null means the clone has no base.</summary>
    public GitBaseDistances? Distances { get; set; }

    public List<IReadOnlyList<string>> DistanceCalls { get; } = new();

    public Exception? DistanceFailure { get; set; }

    /// <summary>Sets <see cref="Distances"/> against origin/main: (branch, not in main, main only) per branch.</summary>
    public void ArrangeDistances(params (string Branch, int NotInBase, int BaseOnly)[] branches) =>
        Distances = new GitBaseDistances(new GitBase("refs/remotes/origin/main", "origin/main", "main"),
            branches.ToDictionary(branch => branch.Branch, branch => new GitBaseDistance(branch.NotInBase, branch.BaseOnly)));

    public Task<GitBaseDistances?> BaseDistancesAsync(string repositoryPath, string? mainBranch, IReadOnlyList<string> branches, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DistanceCalls.Add(branches);
        return DistanceFailure is not null ? Task.FromException<GitBaseDistances?>(DistanceFailure) : Task.FromResult(Distances);
    }

    public Task<GitChangeCount> ChangeCountAsync(string worktreePath, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(Counts.TryGetValue(worktreePath, out var count) ? count : new GitChangeCount(0, 0));
}
