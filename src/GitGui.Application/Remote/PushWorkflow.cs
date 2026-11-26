using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Remote;

public interface IPushWorkflow
{
    Task<OperationOutcome> PushAsync(RemoteActionRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Pushes the current branch to an explicit destination. Never forces and never bypasses hooks:
/// a rejected push changes nothing and tells the user to pull first.
/// </summary>
public sealed class PushWorkflow : IPushWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitRemoteService _remotes;

    public PushWorkflow(MutationRunner runner, IGitRemoteService remotes)
    {
        _runner = runner;
        _remotes = remotes;
    }

    public Task<OperationOutcome> PushAsync(RemoteActionRequest request, CancellationToken cancellationToken = default)
    {
        GitPushTarget? target = null;
        var progress = new RemoteProgressTracker(request.Progress);
        var plan = new MutationPlan(
            "Push",
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                var (resolved, refusal) = await CheckAsync(snapshot, token);
                target = resolved;
                return refusal;
            },
            (snapshot, token) => WriteAsync(snapshot, target!, progress, token))
        {
            Timeout = RemoteTimeouts.Network,
            Interrupted = () => RemoteCancels.Push("Push", target?.Remote, progress),
            ReReadAfterInterrupt = true
        };

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>Why a push cannot start from this state alone, or null. Shared with the view model's hint.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        var branch = status.Branch;
        if (branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to push.";
        }

        if (branch.IsDetached)
        {
            return "HEAD is detached. Switch to a branch in a terminal before pushing.";
        }

        return branch.HasUpstream && branch.AheadBy == 0
            ? $"Nothing to push · {branch.Head} is up to date with {branch.Upstream}"
            : null;
    }

    private async Task<(GitPushTarget?, string?)> CheckAsync(RepositorySnapshot snapshot, CancellationToken token)
    {
        var refusal = Refusal(snapshot.Status);
        if (refusal is not null)
        {
            return (null, refusal);
        }

        var remotes = await _remotes.ListRemotesAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
        return PushTargets.Resolve(snapshot.Status.Branch, remotes);
    }

    private async Task<string> WriteAsync(RepositorySnapshot snapshot, GitPushTarget target, RemoteProgressTracker progress, CancellationToken token)
    {
        await _remotes.PushAsync(snapshot.Session.Root, target, progress, snapshot.Session.Executable, token);
        return target.SetUpstream
            ? $"Published {target.LocalBranch} to {target.Remote} and set it as the upstream"
            : $"Pushed {RemoteText.Count(snapshot.Status.Branch.AheadBy, "commit", "commits")} to {target.Remote}/{target.RemoteBranch}";
    }
}
