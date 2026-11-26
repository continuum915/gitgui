using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>Reads and writes conflicted files for the built-in merge tool.</summary>
public interface IGitConflictService
{
    /// <summary>Reads the path's index stages, re-merges them with <c>merge-file --diff3</c>, and reads the working file.</summary>
    Task<ConflictFile> ReadAsync(string repositoryPath, string relativePath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the working file with <paramref name="text"/> in <paramref name="encoding"/>, only when it still has the bytes
    /// <paramref name="expectedHash"/> names (or <paramref name="overwrite"/> is set). Does not stage it.
    /// </summary>
    Task<ConflictWriteResult> WriteAsync(
        string repositoryPath, string relativePath, string text, ConflictEncoding encoding, string expectedHash, bool overwrite, CancellationToken cancellationToken = default);

    /// <summary><c>git checkout --ours|--theirs -- path</c>: the working file becomes that side. Does not stage it.</summary>
    Task TakeSideAsync(string repositoryPath, string relativePath, ConflictSide side, GitExecutableInfo executable, CancellationToken cancellationToken = default);
}
