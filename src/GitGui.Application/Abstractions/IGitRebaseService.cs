using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// Previews and runs a plain <c>git rebase</c> of HEAD, and continues or skips a paused rebase, cherry-pick or revert.
/// Callers (the rebase workflows) have already checked the repository's state. Results are read from the repository
/// (HEAD, the rebase folder, unmerged entries, the stash ref) rather than Git's text.
/// </summary>
public interface IGitRebaseService
{
    /// <summary>
    /// What rebasing onto <paramref name="ontoRef"/> would do, without moving any ref: ancestry both ways, the commits to
    /// replay, and (Git 2.40+, up to 100 commits) where a simulated replay first conflicts. Throws a refusal when HEAD is
    /// unborn or the ref does not name a commit.
    /// </summary>
    Task<RebasePreview> PreviewAsync(
        string repositoryPath,
        string ontoRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The commits HEAD and <paramref name="ontoRef"/> point at now, refused as <see cref="PreviewAsync"/> is.</summary>
    Task<RebaseCommits> ReadCommitsAsync(
        string repositoryPath,
        string ontoRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>Runs <see cref="RebaseCommand.Arguments"/>. Conflicts are a result (Stopped); a refusal changed nothing.</summary>
    Task<RebaseResult> RebaseAsync(
        string repositoryPath,
        RebaseRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>git rebase|cherry-pick|revert --continue</c> with <c>GIT_EDITOR=:</c>, so each commit keeps its prepared message.
    /// It may stop again at the next conflict. A refusal (conflicts left, unstaged changes) changed nothing.
    /// </summary>
    Task<RebaseResult> ContinueAsync(
        string repositoryPath,
        GitOperationKind kind,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary><c>git rebase|cherry-pick|revert --skip</c>: leaves the current commit out and goes on.</summary>
    Task<RebaseResult> SkipAsync(
        string repositoryPath,
        GitOperationKind kind,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
