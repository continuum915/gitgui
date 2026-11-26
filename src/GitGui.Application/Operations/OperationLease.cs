namespace GitGui.Application.Operations;

/// <summary>
/// Proof that the holder owns the window's single operation slot. Disposing it releases the slot;
/// owners dispose only after the underlying work has actually finished.
/// </summary>
public sealed class OperationLease : IDisposable
{
    private readonly CancellationTokenSource _user = new();
    private readonly CancellationTokenSource _timeout = new();
    private readonly CancellationTokenSource _linked;
    private Action<OperationLease>? _release;

    internal OperationLease(
        string operation,
        TimeSpan timeout,
        CancellationToken caller,
        CancellationToken shutdown,
        Action<OperationLease> release)
    {
        Operation = operation;
        Timeout = timeout;
        _release = release;
        _linked = CancellationTokenSource.CreateLinkedTokenSource(caller, shutdown, _user.Token, _timeout.Token);
        if (timeout > TimeSpan.Zero && timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            _timeout.CancelAfter(timeout);
        }
    }

    public string Operation { get; }

    public TimeSpan Timeout { get; }

    /// <summary>Cancelled by the caller's token, the user, the timeout policy, or window shutdown.</summary>
    public CancellationToken Token => _linked.Token;

    /// <summary>True when the timeout policy (not the user or shutdown) stopped the work.</summary>
    public bool TimedOut => _timeout.IsCancellationRequested && !_user.IsCancellationRequested;

    /// <summary>Asks the running work to stop. The slot is still released only after it has exited.</summary>
    public void Cancel() => _user.Cancel();

    /// <summary>Sentence fragment describing why work stopped, for outcome messages.</summary>
    public string InterruptionReason =>
        TimedOut ? $"stopped after exceeding the {Describe(Timeout)} time limit" : "cancelled";

    public void Dispose()
    {
        var release = Interlocked.Exchange(ref _release, null);
        if (release is null)
        {
            return;
        }

        release(this);
        _linked.Dispose();
        _user.Dispose();
        _timeout.Dispose();
    }

    private static string Describe(TimeSpan span) =>
        span.TotalMinutes >= 1 && span.TotalSeconds % 60 == 0
            ? $"{(int)span.TotalMinutes}-minute"
            : $"{(int)Math.Ceiling(span.TotalSeconds)}-second";
}
