using GitGui.Application.Abstractions;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Stashes;

public enum StashReadStatus
{
    Loaded,

    /// <summary>The repository changed while Git ran; the result must not be shown.</summary>
    Obsolete,

    Failed
}

public sealed record StashResult<T>(StashReadStatus Status, T? Value = default, string? Message = null, string? Details = null)
    where T : class;

/// <summary>
/// What a stash read was issued against. The list is only current for one snapshot revision; a stash's files and
/// diffs never change (a stash is a commit), so those only need the same session.
/// </summary>
public sealed record StashScope(Guid SessionId, int Revision);

public interface IStashWorkflow
{
    /// <summary>The scope of the currently open repository, or null when none is open.</summary>
    StashScope? CurrentScope { get; }

    /// <summary>Reads never take the operation lock. Cancellation surfaces as OperationCanceledException.</summary>
    Task<StashResult<IReadOnlyList<GitStash>>> LoadAsync(StashScope scope, CancellationToken cancellationToken = default);

    /// <summary>The stash's changed tracked files, then the untracked files it saved.</summary>
    Task<StashResult<GitStashDetails>> LoadDetailsAsync(StashScope scope, GitStash stash, CancellationToken cancellationToken = default);

    Task<StashResult<GitDiffContent>> LoadFileDiffAsync(StashScope scope, GitStashFile file, CancellationToken cancellationToken = default);
}

public sealed class StashWorkflow : IStashWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IGitStashService _stashes;
    private readonly IGitHistoryService _history;

    public StashWorkflow(IRepositorySessionService sessions, IGitStashService stashes, IGitHistoryService history)
    {
        _sessions = sessions;
        _stashes = stashes;
        _history = history;
    }

    public StashScope? CurrentScope =>
        _sessions.Current is { } snapshot ? new StashScope(snapshot.Session.Id, snapshot.Revision) : null;

    public Task<StashResult<IReadOnlyList<GitStash>>> LoadAsync(StashScope scope, CancellationToken cancellationToken = default) =>
        ReadAsync(scope, sameRevision: true, (snapshot, token) =>
            _stashes.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, token), cancellationToken);

    public Task<StashResult<GitStashDetails>> LoadDetailsAsync(StashScope scope, GitStash stash, CancellationToken cancellationToken = default) =>
        ReadAsync(scope, sameRevision: false, async (snapshot, token) =>
        {
            var (root, executable) = (snapshot.Session.Root, snapshot.Session.Executable);
            var tracked = await _history.GetDetailsAsync(root, stash.Id, executable, token);
            var files = tracked.Files.Select(file => new GitStashFile(file, stash.Id, IsUntracked: false)).ToList();
            if (stash.UntrackedId is { } untrackedId)
            {
                // The untracked-files commit has no parent, so every file in it reads as added.
                var untracked = await _history.GetDetailsAsync(root, untrackedId, executable, token);
                files.AddRange(untracked.Files.Select(file => new GitStashFile(file, untrackedId, IsUntracked: true)));
            }

            return new GitStashDetails(stash, files);
        }, cancellationToken);

    public Task<StashResult<GitDiffContent>> LoadFileDiffAsync(StashScope scope, GitStashFile file, CancellationToken cancellationToken = default) =>
        ReadAsync(scope, sameRevision: false, (snapshot, token) =>
            _history.GetFileDiffAsync(snapshot.Session.Root, file.CommitId, file.File, snapshot.Session.Executable, token), cancellationToken);

    private async Task<StashResult<T>> ReadAsync<T>(
        StashScope scope,
        bool sameRevision,
        Func<RepositorySnapshot, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
        where T : class
    {
        if (_sessions.Current is not { } snapshot || !Matches(snapshot, scope, sameRevision))
        {
            return new StashResult<T>(StashReadStatus.Obsolete);
        }

        try
        {
            var value = await read(snapshot, cancellationToken);

            // The repository may have moved on while Git was running.
            return _sessions.Current is { } now && Matches(now, scope, sameRevision)
                ? new StashResult<T>(StashReadStatus.Loaded, value)
                : new StashResult<T>(StashReadStatus.Obsolete);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var details = exception is GitCommandException git ? git.Details : null;
            return new StashResult<T>(StashReadStatus.Failed, Message: exception.Message, Details: details);
        }
    }

    private static bool Matches(RepositorySnapshot snapshot, StashScope scope, bool sameRevision) =>
        snapshot.Session.Id == scope.SessionId && (!sameRevision || snapshot.Revision == scope.Revision);
}
