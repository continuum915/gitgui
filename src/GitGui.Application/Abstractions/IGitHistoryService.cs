using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>Read-only history of the current HEAD. Nothing here changes the repository.</summary>
public interface IGitHistoryService
{
    /// <summary>A page of the commits <paramref name="query"/> asks for, newest first. Empty for a repository with no commits.</summary>
    Task<IReadOnlyList<GitCommitSummary>> GetLogAsync(
        string repositoryPath,
        HistoryQuery query,
        int skip,
        int take,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The full id of the commit a 4–40 character hexadecimal (short or full) id names, or null when none does (or several).</summary>
    Task<string?> ResolveCommitAsync(
        string repositoryPath,
        string hexId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The full message and changed files of one commit. The id must be a hexadecimal object id.</summary>
    Task<GitCommitDetails> GetDetailsAsync(
        string repositoryPath,
        string commitId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The diff of one file in a commit against its first parent (empty tree for a root commit).</summary>
    Task<GitDiffContent> GetFileDiffAsync(
        string repositoryPath,
        string commitId,
        GitCommitFile file,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
