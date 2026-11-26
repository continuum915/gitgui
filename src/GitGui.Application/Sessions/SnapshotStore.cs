using GitGui.Domain.Git;

namespace GitGui.Application.Sessions;

/// <summary>Thread-safe owner of the current snapshot: revisioning, obsolete-read rejection, and close.</summary>
internal sealed class SnapshotStore
{
    private readonly object _gate = new();
    private RepositorySnapshot? _current;
    private int _revision;
    private bool _closed;

    public event EventHandler<RepositorySnapshot?>? Changed;

    public RepositorySnapshot? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>Publishes a new session together with its first snapshot; null once closed.</summary>
    public RepositorySnapshot? PublishNew(RepositorySession session, GitRepositoryStatus status)
    {
        RepositorySnapshot snapshot;
        lock (_gate)
        {
            if (_closed)
            {
                return null;
            }

            snapshot = new RepositorySnapshot(session, ++_revision, Copy(status), false);
            _current = snapshot;
        }

        Changed?.Invoke(this, snapshot);
        return snapshot;
    }

    /// <summary>
    /// Publishes a read for the session it started against. Returns null when the session was replaced
    /// or the window closed (obsolete read); returns the existing snapshot when nothing changed.
    /// </summary>
    public RepositorySnapshot? PublishRefresh(Guid sessionId, GitRepositoryStatus status)
    {
        RepositorySnapshot snapshot;
        lock (_gate)
        {
            if (_closed || _current is null || _current.Session.Id != sessionId)
            {
                return null;
            }

            if (!_current.IsStale && _current.Status.SameContentAs(status))
            {
                return _current;
            }

            snapshot = _current with { Revision = ++_revision, Status = Copy(status), IsStale = false };
            _current = snapshot;
        }

        Changed?.Invoke(this, snapshot);
        return snapshot;
    }

    public RepositorySnapshot? MarkStale()
    {
        RepositorySnapshot snapshot;
        lock (_gate)
        {
            if (_closed || _current is null || _current.IsStale)
            {
                return _current;
            }

            snapshot = _current with { Revision = ++_revision, IsStale = true };
            _current = snapshot;
        }

        Changed?.Invoke(this, snapshot);
        return snapshot;
    }

    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
        }
    }

    // Status lists are copied so no caller can mutate a published snapshot.
    private static GitRepositoryStatus Copy(GitRepositoryStatus status) =>
        status with { Files = status.Files.ToArray() };
}
