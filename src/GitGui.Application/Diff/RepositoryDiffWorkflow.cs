using GitGui.Application.Abstractions;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Diff;

/// <summary>Identifies one comparison: the reviewed snapshot, the path, and which side of the index.</summary>
public sealed record DiffRequest(Guid SessionId, int Revision, string Path, GitDiffSide Side);

public enum DiffStatus
{
    Loaded,

    /// <summary>The session or snapshot changed; the result must not be shown.</summary>
    Obsolete,

    Failed
}

public sealed record DiffResult(DiffStatus Status, GitDiffContent? Content = null, string? Message = null, string? Details = null);

public interface IRepositoryDiffWorkflow
{
    /// <summary>Cancellation surfaces as OperationCanceledException so callers can ignore superseded reads.</summary>
    Task<DiffResult> LoadAsync(DiffRequest request, CancellationToken cancellationToken = default);
}

public sealed class RepositoryDiffWorkflow : IRepositoryDiffWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IGitDiffService _diffs;

    public RepositoryDiffWorkflow(IRepositorySessionService sessions, IGitDiffService diffs)
    {
        _sessions = sessions;
        _diffs = diffs;
    }

    public async Task<DiffResult> LoadAsync(DiffRequest request, CancellationToken cancellationToken = default)
    {
        var snapshot = _sessions.Current;
        if (!Matches(snapshot, request) || snapshot!.Find(request.Path) is not { } file)
        {
            return new DiffResult(DiffStatus.Obsolete);
        }

        var side = request.Side == GitDiffSide.WorkingTree && file.IsUntracked ? GitDiffSide.Untracked : request.Side;
        var target = new GitDiffTarget(file.Path, side == GitDiffSide.Staged ? file.OriginalPath : null, side);

        try
        {
            var content = await _diffs.GetDiffAsync(snapshot.Session.Root, target, snapshot.Session.Executable, cancellationToken);

            // A newer snapshot may have been published while Git was running.
            return Matches(_sessions.Current, request)
                ? new DiffResult(DiffStatus.Loaded, content)
                : new DiffResult(DiffStatus.Obsolete);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var details = exception is GitCommandException git ? git.Details : null;
            return new DiffResult(DiffStatus.Failed, Message: exception.Message, Details: details);
        }
    }

    private static bool Matches(RepositorySnapshot? snapshot, DiffRequest request) =>
        snapshot is not null && snapshot.Session.Id == request.SessionId && snapshot.Revision == request.Revision;
}
