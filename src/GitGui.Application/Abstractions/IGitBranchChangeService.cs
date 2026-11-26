using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// Changes that move HEAD or create/remove branches. Callers (the branch workflow) have already
/// validated the target. Nothing here overwrites local changes; the one forced write, <see cref="ForceDeleteAsync"/>, runs
/// only after the user confirmed the commits it leaves unreachable.
/// </summary>
public interface IGitBranchChangeService
{
    /// <summary>
    /// Switches to an existing local branch without forcing. Git refuses, and changes nothing, when the
    /// switch would overwrite local changes. Never creates a branch from a remote one.
    /// </summary>
    Task SwitchAsync(
        string repositoryPath,
        string branchName,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a branch at the current HEAD, optionally switching to it. The name must already be validated
    /// and unused: Git is never asked to overwrite or reset an existing branch.
    /// </summary>
    Task CreateAsync(
        string repositoryPath,
        string branchName,
        bool switchToIt,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates <paramref name="localName"/> at the remote-tracking branch <paramref name="remoteBranch"/> ("origin/x"), set to
    /// track it, and switches to it. Never forced: Git refuses, and creates nothing, when local changes would be overwritten.
    /// The name must already be validated and unused.
    /// </summary>
    Task CheckOutRemoteAsync(
        string repositoryPath,
        string localName,
        string remoteBranch,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a local branch that Git considers fully merged (<c>git branch -d</c>). Git refuses, and the
    /// branch stays, when it has unmerged commits; that refusal changes nothing and is reported as one.
    /// </summary>
    Task DeleteMergedAsync(
        string repositoryPath,
        string branchName,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a local branch whether or not it is merged (<c>git branch -D</c>); its config and reflog go with it. Only the
    /// force-delete dialog, which listed the commits that become unreachable, calls this. Git still refuses the current
    /// branch and one checked out in another worktree; that refusal changes nothing and is reported as one.
    /// </summary>
    Task ForceDeleteAsync(
        string repositoryPath,
        string branchName,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Renames a local branch (<c>git branch -m</c>); its reflog, its <c>branch.&lt;name&gt;.*</c> settings and any worktree
    /// that has it checked out follow. <paramref name="caseOnly"/> uses <c>-M</c>, and only the caller's check that the sole
    /// clash is the branch itself in another case may set it. A refusal (the name exists, the branch is being rebased)
    /// changes nothing and is reported as one.
    /// </summary>
    Task RenameAsync(
        string repositoryPath,
        string oldName,
        string newName,
        bool caseOnly,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the local branch <paramref name="branchName"/> track the remote-tracking branch <paramref name="remoteBranch"/>
    /// ("origin/x", passed to Git as the full <c>refs/remotes/</c> ref so a local branch named "origin/x" cannot win), or stops
    /// it tracking anything when <paramref name="remoteBranch"/> is null. Only <c>branch.&lt;name&gt;.remote/merge</c> change. A
    /// refusal (the remote branch is gone, nothing is tracked) changes nothing and is reported as one.
    /// </summary>
    Task SetUpstreamAsync(
        string repositoryPath,
        string branchName,
        string? remoteBranch,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates <paramref name="branchName"/> at <paramref name="start"/> (<c>git branch</c>, or <c>git switch --create</c> when
    /// <paramref name="switchToIt"/>), always with <c>--track</c> or <c>--no-track</c> so <c>branch.autoSetupMerge</c> never
    /// decides; <c>--track</c> only for a remote start. Never forced: an existing name, or a switch that would overwrite local
    /// changes, makes Git refuse and create nothing; that refusal is reported as one.
    /// </summary>
    Task CreateAtAsync(
        string repositoryPath,
        string branchName,
        BranchStart start,
        bool track,
        bool switchToIt,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
