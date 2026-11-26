using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// Previews and runs <c>git merge</c> into HEAD. Callers (the merge workflow) have already checked the repository's
/// state. Nothing here forces anything: Git refuses rather than overwrite local changes.
/// </summary>
public interface IGitMergeService
{
    /// <summary>
    /// What merging <paramref name="sourceRef"/> would do, without changing anything: ancestry both ways, the number of
    /// commits it brings in, and (Git 2.38+) the paths that would conflict. Throws a refusal when HEAD is unborn or the
    /// source does not name a commit.
    /// </summary>
    Task<MergePreview> PreviewAsync(
        string repositoryPath,
        string sourceRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The commits HEAD and <paramref name="sourceRef"/> point at now, refused as <see cref="PreviewAsync"/> is.</summary>
    Task<MergeCommits> ReadCommitsAsync(
        string repositoryPath,
        string sourceRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <see cref="MergeCommand.Arguments"/>. Conflicts are a result; a refusal (would overwrite local changes,
    /// fast-forward impossible, unrelated histories) changed nothing.
    /// </summary>
    Task<MergeResult> MergeAsync(
        string repositoryPath,
        MergeRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>git merge|rebase|cherry-pick|revert --abort</c>: back to where the operation started. Git restores an autostash
    /// on the way. Throws when Git could not abort (a broken state); nothing here falls back to a reset.
    /// </summary>
    Task AbortAsync(
        string repositoryPath,
        GitOperationKind kind,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The message Git prepared for the merge (MERGE_MSG, else SQUASH_MSG) without comment lines; null when neither exists.</summary>
    Task<string?> ReadMergeMessageAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
