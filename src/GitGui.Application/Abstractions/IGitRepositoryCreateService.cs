using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>Makes repositories that do not exist yet: clone and init. Nothing is left on disk after a failure or Cancel.</summary>
public interface IGitRepositoryCreateService
{
    /// <summary>The folder <paramref name="folderName"/> inside <paramref name="location"/>, and whether a repository can be made there.</summary>
    CreateTarget InspectTarget(string location, string folderName);

    /// <summary>
    /// <c>git clone --progress -- &lt;url&gt; &lt;path&gt;</c>, reporting Git's progress lines. On failure or Cancel the folder is
    /// removed if this call created it; a folder that existed before (empty) is kept.
    /// </summary>
    Task<GitCloneResult> CloneAsync(
        string url,
        string path,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>Creates an empty repository at <paramref name="path"/> whose unborn branch is <paramref name="initialBranch"/>.</summary>
    Task InitAsync(
        string path,
        string initialBranch,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
