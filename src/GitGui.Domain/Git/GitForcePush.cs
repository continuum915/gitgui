namespace GitGui.Domain.Git;

/// <summary>
/// A force push of <see cref="Target"/>. With <paramref name="ExpectedId"/> it is a lease: the remote branch is replaced
/// only if it is still at that commit (the one the dialog showed). Null means plain <c>--force</c>.
/// </summary>
public sealed record GitForcePush(GitPushTarget Target, string? ExpectedId)
{
    public bool IsPlain => ExpectedId is null;

    /// <summary>
    /// <c>push --force-with-lease=refs/heads/&lt;b&gt;:&lt;sha&gt; &lt;remote&gt; refs/heads/&lt;local&gt;:refs/heads/&lt;b&gt;</c>, or
    /// <c>push --force …</c>. No <c>--force-if-includes</c>: Git ignores it when the lease names its expected commit.
    /// Full refs on both sides, so a branch name is never read as an option. Never <c>--no-verify</c>.
    /// </summary>
    public IReadOnlyList<string> Arguments() =>
    [
        "push",
        ExpectedId is { } expected ? $"--force-with-lease=refs/heads/{Target.RemoteBranch}:{expected}" : "--force",
        Target.Remote,
        $"refs/heads/{Target.LocalBranch}:refs/heads/{Target.RemoteBranch}"
    ];
}
