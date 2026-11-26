using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// Reads and runs the commit actions on HEAD: cherry-pick commits from another branch, revert a commit and reset.
/// Callers (the commit-action workflows) have already checked the repository's state. Results are read from the
/// repository (HEAD, CHERRY_PICK_HEAD / REVERT_HEAD, <c>sequencer/</c>, unmerged entries) rather than Git's text.
/// </summary>
public interface IGitCommitActionService
{
    /// <summary>
    /// The commits of <paramref name="branchRef"/> not in HEAD, newest first (<c>log --cherry-mark --right-only
    /// HEAD...&lt;branch&gt;</c>, capped at <see cref="CommitActionSupport.CandidateLimit"/>), with patch-equivalent ones and
    /// merges flagged, and whether a leftover list exists. Throws a refusal when HEAD is unborn or the ref names no commit.
    /// </summary>
    Task<CherryPickPreview> CandidatesAsync(
        string repositoryPath,
        string branchRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <paramref name="candidates"/> with the simulated pick of <paramref name="commitIds"/> (oldest first onto its HEAD,
    /// Git 2.40+, up to 100 commits): where it would first stop, or why there is no prediction. Writes only dangling objects.
    /// </summary>
    Task<CherryPickPreview> PreviewPickAsync(
        string repositoryPath,
        CherryPickPreview candidates,
        IReadOnlyList<string> commitIds,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What reverting <paramref name="commitId"/> on HEAD would do (one simulated step: <c>merge-tree --merge-base=&lt;c&gt;
    /// HEAD &lt;c&gt;^</c>; for a merge, against its first parent). Refused when HEAD is unborn or the id names no commit.
    /// </summary>
    Task<RevertPreview> PreviewRevertAsync(
        string repositoryPath,
        string commitId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <see cref="CommitActionCommand.CherryPick"/> without an editor, after <c>git cherry-pick --quit</c> when
    /// <see cref="CherryPickRequest.ClearLeftover"/> (a leftover list the request did not mention is a refusal). Finished is
    /// <see cref="RebaseOutcome.Replayed"/> (<see cref="RebaseOutcome.UpToDate"/> when every commit was dropped as already
    /// applied); a conflict is <see cref="RebaseOutcome.Stopped"/>; a refusal (a picked change touches a dirty file) changed nothing.
    /// </summary>
    Task<RebaseResult> CherryPickAsync(
        string repositoryPath,
        CherryPickRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>Runs <see cref="CommitActionCommand.Revert"/> without an editor; results and the leftover list as <see cref="CherryPickAsync"/>.</summary>
    Task<RebaseResult> RevertAsync(
        string repositoryPath,
        RevertRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What resetting HEAD to <paramref name="targetId"/> would do (<see cref="ResetPreview"/>): the leaving commits
    /// (<c>target..HEAD</c>, capped at <see cref="CommitActionSupport.LeavingLimit"/>) or how far it moves forward, how many
    /// only the reflog would keep, how many are on the upstream, and what a hard reset loses or replaces. Changes nothing;
    /// refused when HEAD is unborn or the id names no commit.
    /// </summary>
    Task<ResetPreview> ResetPreviewAsync(
        string repositoryPath,
        string targetId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <see cref="CommitActionCommand.Reset"/>. A hard reset with <see cref="ResetRequest.BackUp"/> and uncommitted
    /// tracked changes first stores them as a stash ("GitGui backup before reset to a1b2c3d", <see cref="ResetResult.Backup"/>
    /// is "stash@{0}"); no backup means no reset. Returns where HEAD was, for Undo.
    /// </summary>
    Task<ResetResult> ResetAsync(
        string repositoryPath,
        ResetRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Undoes a soft or mixed reset (<see cref="CommitActionCommand.UndoReset"/>): refused, changing nothing, unless HEAD is
    /// still at <see cref="ResetRequest.TargetId"/> on the same branch (<see cref="ResetResult.Branch"/>).
    /// </summary>
    Task UndoResetAsync(
        string repositoryPath,
        ResetRequest request,
        ResetResult result,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
