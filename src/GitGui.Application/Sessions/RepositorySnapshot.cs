using GitGui.Domain.Git;

namespace GitGui.Application.Sessions;

/// <summary>
/// Repository status at one point in time. Revision changes whenever content or staleness changes,
/// so a captured revision proves the holder reviewed exactly this content.
/// </summary>
public sealed record RepositorySnapshot(
    RepositorySession Session,
    int Revision,
    GitRepositoryStatus Status,
    bool IsStale)
{
    public GitFileStatus? Find(string path) => Status.Files.FirstOrDefault(file => file.Path == path);
}
