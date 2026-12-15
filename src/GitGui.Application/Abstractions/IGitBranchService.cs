using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>Reads the branches of a repository. Nothing here changes the repository.</summary>
public interface IGitBranchService
{
    /// <summary>
    /// Local branches then remote-tracking branches, each sorted by name. Empty for a repository with no
    /// commits. A branch checked out in another worktree carries that worktree's path.
    /// </summary>
    Task<IReadOnlyList<GitBranch>> ListAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The commits only <paramref name="name"/> has: reachable from <paramref name="tipId"/> and from no other local branch,
    /// remote branch, tag or HEAD (<c>rev-list --count</c>, then the newest <see cref="GitBranchLoss.SampleSize"/> with <c>log</c>).
    /// <paramref name="name"/> is a local branch's short name, or a remote-tracking branch's full ref
    /// (<c>refs/remotes/origin/feature/x</c>, for Delete on origin; the remotes' HEADs are left out too).
    /// </summary>
    Task<GitBranchLoss> OnlyHereAsync(
        string repositoryPath,
        string name,
        string tipId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>Whether Git accepts the text as the name of a new branch (<c>git check-ref-format --branch</c>).</summary>
    Task<bool> IsValidNameAsync(
        string repositoryPath,
        string name,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The paths that differ between HEAD and <paramref name="target"/> (a full ref or a commit id), both sides of a rename
    /// included (<c>git diff --name-only --no-renames -z HEAD &lt;target&gt; --</c>). Empty on an unborn HEAD.
    /// </summary>
    Task<IReadOnlyList<string>> DifferingPathsAsync(
        string repositoryPath,
        string target,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
