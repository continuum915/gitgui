using GitGui.Domain.Git;

namespace GitGui.Application.Remote;

/// <summary>A fetch/pull/push bound to the session and snapshot revision the user was looking at.</summary>
/// <param name="Progress">Hears Git's progress reports while the command runs (any thread); null when nobody shows them.</param>
public sealed record RemoteActionRequest(Guid SessionId, int Revision, IProgress<GitProgress>? Progress = null);

public static class RemoteTimeouts
{
    /// <summary>
    /// Network operations have no time limit, like clone: a large transfer is never stopped
    /// by a clock. Cancel is always available.
    /// </summary>
    public static readonly TimeSpan Network = Timeout.InfiniteTimeSpan;
}
