using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// Saves, restores and drops stashes. Callers (the stash workflow) have already checked that <c>stash@{n}</c> is the
/// stash the user chose. Nothing here forces anything: Git refuses rather than overwrite local changes.
/// </summary>
public interface IGitStashChangeService
{
    /// <summary>
    /// <c>git stash push</c>, with <c>-u</c> when <paramref name="includeUntracked"/>. A blank message keeps Git's
    /// "WIP on &lt;branch&gt;". Throws a refusal when Git saved nothing.
    /// </summary>
    Task PushAsync(
        string repositoryPath,
        string? message,
        bool includeUntracked,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>git stash pop</c> when <paramref name="drop"/>, otherwise <c>git stash apply</c>. Conflicts are a result (the
    /// stash is kept); "would overwrite local changes" is a refusal with nothing changed.
    /// </summary>
    Task<GitStashApplyResult> ApplyAsync(
        string repositoryPath,
        int index,
        bool drop,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-applies the newest stash (<c>stash@{0}</c>) with <c>--index</c>, so staged changes come back staged; when Git can't
    /// restore the index (it then changes nothing), applies it without. <c>pop</c> when <paramref name="drop"/>. Conflicts
    /// are a result (the stash is kept); "would overwrite local changes" is a refusal.
    /// </summary>
    Task<GitStashReapply> ReapplyAsync(
        string repositoryPath,
        bool drop,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary><c>git stash drop stash@{n}</c>.</summary>
    Task DropAsync(
        string repositoryPath,
        int index,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
