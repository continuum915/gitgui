using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>The repository's tags.</summary>
public interface IGitTagService
{
    /// <summary>Every tag that points at a commit, newest first (<c>git for-each-ref refs/tags --sort=-creatordate</c>).</summary>
    Task<IReadOnlyList<GitTag>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>Git accepts <paramref name="name"/> as a new tag's name (<c>git check-ref-format refs/tags/&lt;name&gt;</c>).</summary>
    Task<bool> IsValidNameAsync(string repositoryPath, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tags <paramref name="commitId"/>: annotated with <paramref name="message"/> (<c>git tag -a</c>, signed when Git's
    /// configuration says so), or lightweight when it is null.
    /// </summary>
    Task CreateAsync(string repositoryPath, string name, string? message, string commitId, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>The remotes' names (<c>git remote</c>), in Git's order.</summary>
    Task<IReadOnlyList<string>> ListRemotesAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pushes one tag (<c>git push &lt;remote&gt; refs/tags/&lt;name&gt;</c>), or every tag when <paramref name="name"/> is null
    /// (<c>git push &lt;remote&gt; --tags</c>). Progress, failures and sign-in as for any push.
    /// </summary>
    Task PushAsync(string repositoryPath, string remote, string? name, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>Asks <paramref name="remote"/> whether it has the tag (<c>git ls-remote</c>, a network call); throws when it can't be reached.</summary>
    Task<bool> ExistsOnRemoteAsync(string repositoryPath, string remote, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks out the tag's commit with no branch (<c>git switch --detach refs/tags/&lt;name&gt;</c>). Git refuses, changing
    /// nothing, when uncommitted changes would be overwritten.
    /// </summary>
    Task CheckOutDetachedAsync(string repositoryPath, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>Deletes the tag here (<c>git tag -d</c>).</summary>
    Task DeleteAsync(string repositoryPath, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>Deletes the tag on <paramref name="remote"/> (<c>git push --delete &lt;remote&gt; refs/tags/&lt;name&gt;</c>).</summary>
    Task DeleteOnRemoteAsync(string repositoryPath, string remote, string name, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default);
}
