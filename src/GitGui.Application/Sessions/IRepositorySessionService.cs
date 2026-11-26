using GitGui.Application.Operations;

namespace GitGui.Application.Sessions;

public interface IRepositorySessionService
{
    /// <summary>The active validated session's latest snapshot; null before the first successful open.</summary>
    RepositorySnapshot? Current { get; }

    event EventHandler<RepositorySnapshot?>? SnapshotChanged;

    /// <summary>
    /// Finds Git without opening anything. A found Git is reused by every later open; a missing one is looked
    /// for again on the next check or open, so installing Git needs no restart.
    /// </summary>
    Task<GitAvailability> CheckGitAsync(CancellationToken cancellationToken = default);

    /// <summary>Validates and opens a repository. A failed open leaves the previous session active.</summary>
    Task<OperationOutcome> OpenAsync(string candidatePath, CancellationToken cancellationToken = default);

    Task<OperationOutcome> RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>Refreshes inside an operation the caller already admitted (no second admission).</summary>
    Task<OperationOutcome> RefreshAsync(OperationLease lease, CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-reads status inside an operation whose lease was cancelled, once its Git process has exited: the lease's own
    /// cancellation is ignored and only <paramref name="cancellationToken"/> limits the read.
    /// </summary>
    Task<OperationOutcome> RefreshAfterInterruptAsync(OperationLease lease, CancellationToken cancellationToken);

    /// <summary>Blocks mutations until a refresh succeeds, e.g. after an interrupted write.</summary>
    void MarkStale();

    /// <summary>Stops all further publication (window closed).</summary>
    void Close();
}
