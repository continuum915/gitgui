using GitGui.Domain.Git;

namespace GitGui.Application.Remote;

/// <summary>
/// Sits between Git's progress and the caller's: records every report in a <see cref="GitProgressLog"/> (synchronously,
/// on the reporting thread) before passing it on, so a workflow knows the last phase when it words a cancel. One per run.
/// </summary>
public sealed class RemoteProgressTracker : IProgress<GitProgress>
{
    private readonly IProgress<GitProgress>? _inner;

    public RemoteProgressTracker(IProgress<GitProgress>? inner) => _inner = inner;

    public GitProgressLog Log { get; } = new();

    /// <summary>The latest report, or null before Git has reported anything.</summary>
    public GitProgress? Last => Log.Current;

    public void Report(GitProgress value)
    {
        Log.Record(value);
        _inner?.Report(value);
    }
}
