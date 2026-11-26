using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitHunkService
{
    /// <summary>
    /// Reads the file's diff again and applies just the requested hunk: to the index (stage), reversed from the index
    /// (unstage) or reversed in the working tree (discard; the caller backs up first). The patch is cut from Git's own
    /// bytes, so line endings and encodings are kept exactly.
    /// </summary>
    Task<HunkApplyResult> ApplyAsync(
        string repositoryPath,
        GitHunkRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
