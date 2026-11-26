using GitGui.Domain.Git;

namespace GitGui.Application.Remote;

/// <summary>Decides where a push goes, from the branch's upstream and the configured remotes. Never guesses between remotes.</summary>
public static class PushTargets
{
    private const string DefaultRemote = "origin";

    /// <summary>A target, or a refusal message explaining what the user needs to do.</summary>
    public static (GitPushTarget? Target, string? Refusal) Resolve(
        GitRepositoryBranchStatus branch,
        IReadOnlyList<string> remotes)
    {
        if (remotes.Count == 0)
        {
            return (null, "This repository has no remote. Add one in a terminal (git remote add origin <url>), then push.");
        }

        return branch.HasUpstream ? FromUpstream(branch, remotes) : Publish(branch, remotes);
    }

    private static (GitPushTarget?, string?) FromUpstream(GitRepositoryBranchStatus branch, IReadOnlyList<string> remotes)
    {
        // Remote names may contain '/', so match the longest remote that prefixes the upstream name.
        var remote = remotes
            .Where(name => branch.Upstream!.StartsWith(name + "/", StringComparison.Ordinal))
            .OrderByDescending(name => name.Length)
            .FirstOrDefault();

        return remote is null
            ? (null, $"The upstream '{branch.Upstream}' is not a configured remote branch. Choose another with Set upstream… on the branch.")
            : (new GitPushTarget(remote, branch.Head, branch.Upstream![(remote.Length + 1)..], SetUpstream: false), null);
    }

    private static (GitPushTarget?, string?) Publish(GitRepositoryBranchStatus branch, IReadOnlyList<string> remotes)
    {
        var remote = remotes.Contains(DefaultRemote) ? DefaultRemote : remotes.Count == 1 ? remotes[0] : null;
        return remote is null
            ? (null, $"'{branch.Head}' has no upstream and there are several remotes ({string.Join(", ", remotes)}). Choose one in a terminal: git push -u <remote> {branch.Head}.")
            : (new GitPushTarget(remote, branch.Head, branch.Head, SetUpstream: true), null);
    }
}
