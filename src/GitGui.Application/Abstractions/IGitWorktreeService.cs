using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>The worktrees of the clone that <c>repositoryPath</c> belongs to.</summary>
public interface IGitWorktreeService
{
    /// <summary>Every worktree of the clone, main first, including detached, locked and missing ones.</summary>
    Task<IReadOnlyList<GitWorktree>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>git worktree add</c>, never with <c>--force</c>: a branch another worktree has makes Git refuse. The folder must be
    /// missing or empty; one the run created is removed if it fails.
    /// </summary>
    Task AddAsync(string repositoryPath, GitWorktreeAdd add, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary><c>git worktree remove</c> at the given force. The branch is never deleted.</summary>
    Task RemoveAsync(string repositoryPath, string worktreePath, WorktreeRemoveForce force, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary><c>git worktree prune</c>: forgets worktrees whose folder is gone (not locked ones).</summary>
    Task PruneAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>Changed and untracked files in the worktree at <paramref name="worktreePath"/>.</summary>
    Task<GitChangeCount> ChangeCountAsync(string worktreePath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// The base (origin's default branch; else that of the remote <paramref name="mainBranch"/> tracks; else a local main or
    /// master) and each of <paramref name="branches"/> counted against it, from local refs. Null when there is no base. On Git
    /// older than 2.41 this is one Git call per branch, so callers cap the list.
    /// </summary>
    Task<GitBaseDistances?> BaseDistancesAsync(string repositoryPath, string? mainBranch, IReadOnlyList<string> branches, GitExecutableInfo executable, CancellationToken cancellationToken = default);
}
