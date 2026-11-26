using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitInstallationService
{
    Task<GitExecutableInfo> ResolveAsync(
        GitInstallationRequest request,
        CancellationToken cancellationToken = default);
}
