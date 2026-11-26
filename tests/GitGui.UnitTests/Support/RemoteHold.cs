using GitGui.Application.Operations;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>
/// Stands in for a running fetch, pull or push (<see cref="FakeGit.RemoteHook"/>): reports the given progress, as Git
/// would have printed it, then holds until cancelled.
/// </summary>
internal sealed class RemoteHold
{
    private readonly GitProgress[] _reports;
    private volatile bool _holding;

    public RemoteHold(params GitProgress[] reports) => _reports = reports;

    public static GitProgress Receiving => new("Receiving objects", 42) { Done = 254, Total = 606 };

    public static GitProgress UpdatingFiles => new("Updating your files", 18) { Done = 1081, Total = 6004, ChangesFiles = true };

    public static GitProgress Writing(int percent) => new("Writing objects", percent) { Done = percent == 100 ? 3 : 1, Total = 3 };

    public static GitProgress ServerResolving => new("Resolving deltas", 66) { Remote = true, RemoteName = "origin" };

    public bool Holding => _holding;

    /// <summary>Starts <paramref name="action"/> with this hold installed, cancels it once held and returns its outcome.</summary>
    public async Task<OperationOutcome> CancelAsync(Harness harness, Func<Task<OperationOutcome>> action)
    {
        harness.Git.RemoteHook = HoldAsync;
        var running = action();
        await Ui.UntilAsync(() => Holding);
        harness.Coordinator.CancelActive();
        return await running;
    }

    public async Task HoldAsync(IProgress<GitProgress>? progress, CancellationToken token)
    {
        foreach (var report in _reports)
        {
            progress?.Report(report);
        }

        _holding = true;
        await Task.Delay(Timeout.Infinite, token);
    }
}

/// <summary>An <see cref="IProgress{T}"/> that records synchronously (Progress&lt;T&gt; posts to a context).</summary>
internal sealed class ProgressRecorder : IProgress<GitProgress>
{
    public List<GitProgress> Reports { get; } = new();

    public void Report(GitProgress value)
    {
        lock (Reports)
        {
            Reports.Add(value);
        }
    }
}
