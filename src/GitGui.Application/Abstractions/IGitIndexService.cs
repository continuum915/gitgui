using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitIndexService
{
    /// <summary>Stages exactly these paths; they are treated literally, never as pathspec patterns.</summary>
    Task StageAsync(
        string repositoryPath,
        IReadOnlyList<string> relativePaths,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary><c>git rm -- paths</c>: removes them from the index and the working tree (resolving a conflict by deleting).</summary>
    Task RemoveAsync(
        string repositoryPath,
        IReadOnlyList<string> relativePaths,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 1-based line numbers in the working file that look like leftover conflict markers (<c>&lt;&lt;&lt;&lt;&lt;&lt;&lt; </c>,
    /// <c>=======</c>, <c>&gt;&gt;&gt;&gt;&gt;&gt;&gt; </c>, <c>||||||| </c>). Empty for a missing file.
    /// </summary>
    Task<IReadOnlyList<int>> FindConflictMarkersAsync(
        string repositoryPath,
        string relativePath,
        CancellationToken cancellationToken = default);

    /// <summary>Unstages exactly these paths, including repositories that have no first commit yet.</summary>
    Task UnstageAsync(
        string repositoryPath,
        IReadOnlyList<string> relativePaths,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
