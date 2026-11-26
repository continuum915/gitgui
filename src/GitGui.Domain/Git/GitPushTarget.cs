namespace GitGui.Domain.Git;

/// <summary>An explicit push destination: the local branch, the remote, and the branch name on that remote.</summary>
/// <param name="SetUpstream">True when publishing a branch that has no upstream yet.</param>
public sealed record GitPushTarget(string Remote, string LocalBranch, string RemoteBranch, bool SetUpstream);
