using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitDiffService
{
    /// <summary>Reads a read-only unified diff. Never runs external diff tools or text conversion filters.</summary>
    Task<GitDiffContent> GetDiffAsync(
        string repositoryPath,
        GitDiffTarget target,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
