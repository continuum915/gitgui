using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Remote;

public interface IPullWorkflow
{
    Task<OperationOutcome> PullAsync(RemoteActionRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Pull is deliberately fast-forward only: it can never create a merge commit, start a rebase or leave
/// conflicts behind. Diverged history is reported for the user to resolve explicitly.
/// </summary>
public sealed class PullWorkflow : IPullWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitRemoteService _remotes;

    public PullWorkflow(MutationRunner runner, IGitRemoteService remotes)
    {
        _runner = runner;
        _remotes = remotes;
    }

    public Task<OperationOutcome> PullAsync(RemoteActionRequest request, CancellationToken cancellationToken = default)
    {
        var progress = new RemoteProgressTracker(request.Progress);
        var plan = new MutationPlan(
            "Pull",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Refusal(snapshot.Status)),
            (snapshot, token) => WriteAsync(snapshot, progress, token))
        {
            Timeout = RemoteTimeouts.Network,
            Interrupted = () => RemoteCancels.Pull(progress),
            ReReadAfterInterrupt = true
        };

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>Why a pull cannot start from this state, or null. Shared with the view model's hint.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before pulling.";
        }

        if (status.HasConflicts)
        {
            return "Resolve merge conflicts in your merge tool before pulling.";
        }

        if (status.Branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to pull into.";
        }

        if (status.Branch.IsDetached)
        {
            return "HEAD is detached. Switch to a branch in a terminal before pulling.";
        }

        return status.Branch.HasUpstream
            ? null
            : $"'{status.Branch.Head}' has no upstream branch to pull from. Push it first to set one.";
    }

    private async Task<string> WriteAsync(RepositorySnapshot snapshot, RemoteProgressTracker progress, CancellationToken token)
    {
        var moved = await _remotes.PullFastForwardAsync(snapshot.Session.Root, progress, snapshot.Session.Executable, token);
        var branch = snapshot.Status.Branch;
        if (moved)
        {
            return $"Pulled {branch.Upstream} into {branch.Head} (fast-forward)";
        }

        var remotes = await _remotes.ListRemotesAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
        return $"{branch.Head} is up to date with {RemoteText.RemoteOf(branch, remotes)}";
    }
}
