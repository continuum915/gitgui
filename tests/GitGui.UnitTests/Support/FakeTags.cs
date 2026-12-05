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

    /// <summary>The tags the remote has; asking it throws <see cref="RemoteFailure"/> when set.</summary>
    public HashSet<string> OnRemote { get; } = [];

    public Exception? RemoteFailure { get; set; }

    /// <summary>Holds the remote check until completed, to test the dialog while it waits.</summary>
    public TaskCompletionSource? RemoteHold { get; set; }

    public List<string> DeletedHere { get; } = [];

    public List<string> CheckedOut { get; } = [];

    /// <summary>Thrown by the detached checkout (Git refusing because of local changes).</summary>
    public Exception? CheckOutFailure { get; set; }

    public Task CheckOutDetachedAsync(string repositoryPath, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (CheckOutFailure is not null)
        {
            return Task.FromException(CheckOutFailure);
        }

        CheckedOut.Add(name);
        return Task.CompletedTask;
    }

    public List<(string Remote, string Name)> DeletedOnRemote { get; } = [];

    public async Task<bool> ExistsOnRemoteAsync(string repositoryPath, string remote, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (RemoteHold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }

        return RemoteFailure is not null ? throw RemoteFailure : OnRemote.Contains(name);
    }

    public Task DeleteAsync(string repositoryPath, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DeletedHere.Add(name);
        Tags.RemoveAll(tag => tag.Name == name);
        return Task.CompletedTask;
    }

    public Task DeleteOnRemoteAsync(string repositoryPath, string remote, string name, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (PushFailure is not null)
        {
            return Task.FromException(PushFailure);
        }

        DeletedOnRemote.Add((remote, name));
        OnRemote.Remove(name);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<GitTag>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ListCalls++;
        return ListFailure is not null ? Task.FromException<IReadOnlyList<GitTag>>(ListFailure) : Task.FromResult<IReadOnlyList<GitTag>>(Tags.ToArray());
    }
}
