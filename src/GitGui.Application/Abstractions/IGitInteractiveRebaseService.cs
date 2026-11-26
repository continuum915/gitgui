using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// Reads, previews and runs an interactive rebase of the current branch's recent commits.
/// Git never opens an editor: the plan is written as the todo up front, and new messages are applied from files.
/// Continue, Skip and Abort of the running rebase are <see cref="IGitRebaseService"/>'s and the abort service's.
/// </summary>
public interface IGitInteractiveRebaseService
{
    /// <summary>
    /// The commits after <paramref name="startId"/> (or the default start when null) up to HEAD, and the other starts that
    /// may be chosen. Throws a refusal when HEAD is unborn or <paramref name="startId"/> is not an editable start.
    /// Also removes message folders a finished or aborted rebase left behind.
    /// </summary>
    Task<RebaseRange> RangeAsync(
        string repositoryPath,
        string? startId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>Simulates <paramref name="plan"/> until its first conflict (Git 2.40+, up to 100 rows) without moving any ref.</summary>
    Task<RebasePlanPreview> PreviewAsync(
        string repositoryPath,
        RebasePlan plan,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="plan"/>. Finished is <see cref="RebaseOutcome.Replayed"/>; it may stop at an edit step
    /// (<see cref="RebaseOutcome.EditStopped"/>) or a conflict (<see cref="RebaseOutcome.Stopped"/>). A refusal changed nothing.
    /// </summary>
    Task<RebaseResult> RunAsync(
        string repositoryPath,
        RebasePlan plan,
        bool autoStash,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
