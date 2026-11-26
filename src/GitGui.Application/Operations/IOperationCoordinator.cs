namespace GitGui.Application.Operations;

/// <summary>Admits at most one open/refresh/mutation per window; competing requests are rejected, never queued.</summary>
public interface IOperationCoordinator
{
    bool IsBusy { get; }

    /// <summary>The running operation's name (e.g. "Fetch"), or null when idle. Shown beside Cancel.</summary>
    string? ActiveOperation { get; }

    /// <summary>True once <see cref="Shutdown"/> was called: the window is closing.</summary>
    bool IsShutDown { get; }

    event EventHandler? BusyChanged;

    /// <summary>
    /// Returns null when another operation is running or the window is shutting down.
    /// <paramref name="timeout"/> overrides the coordinator's default time limit for this operation only.
    /// </summary>
    OperationLease? TryBegin(string operation, CancellationToken cancellationToken = default, TimeSpan? timeout = null);

    /// <summary>Asks the running operation to stop; false when nothing is running. Does not refuse new work.</summary>
    bool CancelActive();

    /// <summary>Cancels owned work and refuses new operations.</summary>
    void Shutdown();
}
