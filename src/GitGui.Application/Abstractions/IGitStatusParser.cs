using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitStatusParser
{
    GitRepositoryStatus Parse(string porcelainV2Output);
}
