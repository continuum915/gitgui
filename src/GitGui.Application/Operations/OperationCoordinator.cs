namespace GitGui.Application.Operations;

public sealed class OperationCoordinator : IOperationCoordinator
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TimeSpan _timeout;
    private OperationLease? _active;

    /// <summary>Default time limit for one operation; pass <see cref="Timeout.InfiniteTimeSpan"/> to disable.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    public OperationCoordinator(TimeSpan? timeout = null) => _timeout = timeout ?? DefaultTimeout;

    public event EventHandler? BusyChanged;

    public bool IsShutDown => _shutdown.IsCancellationRequested;

    public bool IsBusy
    {
        get
        {
            lock (_gate)
            {
                return _active is not null;
            }
        }
    }

    public string? ActiveOperation
    {
        get
        {
            lock (_gate)
            {
                return _active?.Operation;
            }
        }
    }

    public OperationLease? TryBegin(string operation, CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        OperationLease lease;
        lock (_gate)
        {
            if (_active is not null || _shutdown.IsCancellationRequested)
            {
                return null;
            }

            lease = new OperationLease(operation, timeout ?? _timeout, cancellationToken, _shutdown.Token, Release);
            _active = lease;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
        return lease;
    }

    public bool CancelActive()
    {
        OperationLease? active;
        lock (_gate)
        {
            active = _active;
        }

        active?.Cancel();
        return active is not null;
    }

    public void Shutdown() => _shutdown.Cancel();

    private void Release(OperationLease lease)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_active, lease))
            {
                return;
            }

            _active = null;
        }

        BusyChanged?.Invoke(this, EventArgs.Empty);
    }
}
