using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>The repository's tags.</summary>
public interface IGitTagService
{
    /// <summary>Every tag that points at a commit, newest first (<c>git for-each-ref refs/tags --sort=-creatordate</c>).</summary>
    Task<IReadOnlyList<GitTag>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default);
}
