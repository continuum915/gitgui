using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>The repository's tags as a list the test fills; records every list call and can be told to fail.</summary>
internal sealed class FakeTags : IGitTagService
{
    public List<GitTag> Tags { get; } = [];

    public int ListCalls { get; private set; }

    public Exception? ListFailure { get; set; }

    public List<(string Name, string? Message, string CommitId)> Created { get; } = [];

    public Task<bool> IsValidNameAsync(string repositoryPath, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(name.Length > 0 && !name.StartsWith('-') && !name.Contains(' ') && !name.Contains(".."));

    public Task CreateAsync(string repositoryPath, string name, string? message, string commitId, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        Created.Add((name, message, commitId));
        Tags.Insert(0, new GitTag(name, commitId, message is not null, DateTimeOffset.Now));
        return Task.CompletedTask;
    }

    public List<string> Remotes { get; } = ["origin"];

    public List<(string Remote, string? Name)> Pushed { get; } = [];

    public Exception? PushFailure { get; set; }

    public Task<IReadOnlyList<string>> ListRemotesAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(Remotes.ToArray());

    public Task PushAsync(string repositoryPath, string remote, string? name, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (PushFailure is not null)
        {
            return Task.FromException(PushFailure);
        }

        Pushed.Add((remote, name));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<GitTag>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ListCalls++;
        return ListFailure is not null ? Task.FromException<IReadOnlyList<GitTag>>(ListFailure) : Task.FromResult<IReadOnlyList<GitTag>>(Tags.ToArray());
    }
}
