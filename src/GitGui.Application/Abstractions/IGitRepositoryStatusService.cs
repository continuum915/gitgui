using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitRepositoryStatusService
{
    Task<GitRepositoryStatus> GetStatusAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
