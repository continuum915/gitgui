using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>Read-only blame of one file. Nothing here changes the repository.</summary>
public interface IGitBlameService
{
    /// <summary>
    /// Blames <paramref name="path"/> as of <paramref name="revision"/> (a hexadecimal commit id), or the working file when
    /// it is null (lines not in HEAD come back as <see cref="BlameCommit.UncommittedId"/>). <paramref name="ignoreWhitespace"/>
    /// is <c>-w</c>. A binary, too large or missing file comes back as that <see cref="BlameFileKind"/> without blaming; any
    /// other refusal (a configured <c>blame.ignoreRevsFile</c> that does not exist) throws with Git's output as Details.
    /// </summary>
    Task<BlameFile> BlameAsync(
        string repositoryPath,
        string? revision,
        string path,
        bool ignoreWhitespace,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
