using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>The repository's tags as a list the test fills; records every list call and can be told to fail.</summary>
internal sealed class FakeTags : IGitTagService
{
    public List<GitTag> Tags { get; } = [];

    public int ListCalls { get; private set; }

    public Exception? ListFailure { get; set; }

    public Task<IReadOnlyList<GitTag>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ListCalls++;
        return ListFailure is not null ? Task.FromException<IReadOnlyList<GitTag>>(ListFailure) : Task.FromResult<IReadOnlyList<GitTag>>(Tags.ToArray());
    }
}
