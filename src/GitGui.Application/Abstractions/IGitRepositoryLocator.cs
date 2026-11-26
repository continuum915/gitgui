using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitRepositoryLocator
{
    bool CandidateDirectoryExists(string candidatePath);

    /// <summary>Resolves the canonical worktree root using the session's already-resolved executable.</summary>
    Task<string> ResolveRepositoryRootAsync(
        string candidatePath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
