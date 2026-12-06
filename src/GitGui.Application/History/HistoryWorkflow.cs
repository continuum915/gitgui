using GitGui.Application.Abstractions;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.History;

public enum HistoryStatus
{
    Loaded,

    /// <summary>The repository or its HEAD changed while Git ran; the result must not be shown.</summary>
    Obsolete,

    Failed
}

public sealed record HistoryResult<T>(HistoryStatus Status, T? Value = default, string? Message = null, string? Details = null)
    where T : class;

/// <summary>
/// What a history read was issued against. History depends only on the session and where HEAD pointed,
/// so file edits (which change the snapshot revision) do not invalidate it; a new commit does.
/// </summary>
public sealed record HistoryScope(Guid SessionId, string? HeadId);

public sealed record HistoryPageRequest(HistoryScope Scope, int Skip, int Take)
{
    /// <summary>What to list; the empty query lists HEAD's history.</summary>
    public HistoryQuery Query { get; init; } = HistoryQuery.Empty;
}

public sealed record CommitDetailsRequest(HistoryScope Scope, string CommitId);

public sealed record CommitFileRequest(HistoryScope Scope, string CommitId, GitCommitFile File);

public interface IHistoryWorkflow
{
    /// <summary>The scope of the currently open repository, or null when none is open.</summary>
    HistoryScope? CurrentScope { get; }

    /// <summary>Reads never take the operation lock. Cancellation surfaces as OperationCanceledException.</summary>
    Task<HistoryResult<IReadOnlyList<GitCommitSummary>>> LoadPageAsync(HistoryPageRequest request, CancellationToken cancellationToken = default);

    Task<HistoryResult<GitCommitDetails>> LoadDetailsAsync(CommitDetailsRequest request, CancellationToken cancellationToken = default);

    /// <summary>The full id of the commit <paramref name="hexId"/> (4–40 hex characters) names, or null when none does.</summary>
    Task<string?> ResolveCommitAsync(HistoryScope scope, string hexId, CancellationToken cancellationToken = default);

    Task<HistoryResult<GitDiffContent>> LoadFileDiffAsync(CommitFileRequest request, CancellationToken cancellationToken = default);
}

public sealed class HistoryWorkflow : IHistoryWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IGitHistoryService _history;

    public HistoryWorkflow(IRepositorySessionService sessions, IGitHistoryService history)
    {
        _sessions = sessions;
        _history = history;
    }

    public HistoryScope? CurrentScope =>
        _sessions.Current is { } snapshot ? new HistoryScope(snapshot.Session.Id, snapshot.Status.Branch.HeadId) : null;

    public Task<HistoryResult<IReadOnlyList<GitCommitSummary>>> LoadPageAsync(HistoryPageRequest request, CancellationToken cancellationToken = default) =>
        ReadAsync(request.Scope, (snapshot, token) =>
            _history.GetLogAsync(snapshot.Session.Root, request.Query, request.Skip, request.Take, snapshot.Session.Executable, token), cancellationToken);

    public async Task<string?> ResolveCommitAsync(HistoryScope scope, string hexId, CancellationToken cancellationToken = default) =>
        (await ReadAsync(scope, async (snapshot, token) =>
            await _history.ResolveCommitAsync(snapshot.Session.Root, hexId, snapshot.Session.Executable, token) ?? string.Empty, cancellationToken)).Value is { Length: > 0 } id
            ? id
            : null;

    public Task<HistoryResult<GitCommitDetails>> LoadDetailsAsync(CommitDetailsRequest request, CancellationToken cancellationToken = default) =>
        ReadAsync(request.Scope, (snapshot, token) =>
            _history.GetDetailsAsync(snapshot.Session.Root, request.CommitId, snapshot.Session.Executable, token), cancellationToken);

    public Task<HistoryResult<GitDiffContent>> LoadFileDiffAsync(CommitFileRequest request, CancellationToken cancellationToken = default) =>
        ReadAsync(request.Scope, (snapshot, token) =>
            _history.GetFileDiffAsync(snapshot.Session.Root, request.CommitId, request.File, snapshot.Session.Executable, token), cancellationToken);

    private async Task<HistoryResult<T>> ReadAsync<T>(
        HistoryScope scope,
        Func<RepositorySnapshot, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
        where T : class
    {
        if (_sessions.Current is not { } snapshot || !Matches(snapshot, scope))
        {
            return new HistoryResult<T>(HistoryStatus.Obsolete);
        }

        try
        {
            var value = await read(snapshot, cancellationToken);

            // The repository may have moved on while Git was running.
            return _sessions.Current is { } now && Matches(now, scope)
                ? new HistoryResult<T>(HistoryStatus.Loaded, value)
                : new HistoryResult<T>(HistoryStatus.Obsolete);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var details = exception is GitCommandException git ? git.Details : null;
            return new HistoryResult<T>(HistoryStatus.Failed, Message: exception.Message, Details: details);
        }
    }

    private static bool Matches(RepositorySnapshot snapshot, HistoryScope scope) =>
        snapshot.Session.Id == scope.SessionId && snapshot.Status.Branch.HeadId == scope.HeadId;
}
