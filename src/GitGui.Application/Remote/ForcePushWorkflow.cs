using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Remote;

/// <summary>
/// What a force push would do, read when the dialog opens: the target, the remote commit it expects (the lease), and the
/// commits on the remote that the branch does not have, which the push removes (at most <see cref="ForcePushWorkflow.Limit"/>).
/// </summary>
public sealed record ForcePushPlan(GitPushTarget Target, string TrackingRef, string ExpectedId, IReadOnlyList<GitCommitSummary> Overwritten, int OverwrittenCount)
{
    public string RemoteBranch => $"{Target.Remote}/{Target.RemoteBranch}";

    public GitForcePush Push(bool plain) => new(Target, plain ? null : ExpectedId);
}

/// <summary>A plan, or why there is none. A read: it never takes the operation lock.</summary>
public sealed record ForcePushPlanResult(ForcePushPlan? Plan, string? Problem = null, string? Details = null);

/// <summary>Force push what the dialog showed; <paramref name="Plain"/> skips the lease (plain <c>--force</c>).</summary>
/// <param name="Progress">Hears Git's progress reports while the push runs (any thread); null when nobody shows them.</param>
public sealed record ForcePushRequest(Guid SessionId, int Revision, ForcePushPlan Plan, bool Plain, IProgress<GitProgress>? Progress = null);

public interface IForcePushWorkflow
{
    Task<ForcePushPlanResult> ReadPlanAsync(CancellationToken cancellationToken = default);

    Task<OperationOutcome> PushAsync(ForcePushRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Force push behind a warning: with a lease pinned to the remote commit the
/// dialog showed by default, or plain <c>--force</c>. Never skips hooks.
/// </summary>
public sealed class ForcePushWorkflow : IForcePushWorkflow
{
    /// <summary>The dialog lists at most this many overwritten commits, plus "and N more".</summary>
    public const int Limit = 50;

    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitRemoteService _remotes;

    public ForcePushWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitRemoteService remotes)
    {
        _runner = runner;
        _sessions = sessions;
        _remotes = remotes;
    }

    /// <summary>Why a force push cannot start from this state, or null. Shared with the menu item's hint.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        var branch = status.Branch;
        if (branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to push.";
        }

        if (branch.IsDetached)
        {
            return "HEAD is detached. Switch to a branch before force pushing.";
        }

        return branch.HasUpstream ? null : $"'{branch.Head}' has no upstream to replace. Use Push to publish it.";
    }

    public async Task<ForcePushPlanResult> ReadPlanAsync(CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new ForcePushPlanResult(null, "Open a repository first.");
        }

        if (Refusal(snapshot.Status) is { } refusal)
        {
            return new ForcePushPlanResult(null, refusal);
        }

        try
        {
            return await PlanAsync(snapshot, cancellationToken);
        }
        catch (GitCommandException exception)
        {
            return new ForcePushPlanResult(null, exception.Message, exception.Details);
        }
    }

    public Task<OperationOutcome> PushAsync(ForcePushRequest request, CancellationToken cancellationToken = default)
    {
        var plan = request.Plan;
        var operation = request.Plain ? "Force push" : "Force push with lease";
        var progress = new RemoteProgressTracker(request.Progress);
        var mutation = new MutationPlan(
            operation,
            request.SessionId,
            request.Revision,
            (snapshot, token) => CheckAsync(plan, snapshot, token),
            async (snapshot, token) =>
            {
                await _remotes.ForcePushAsync(snapshot.Session.Root, plan.Push(request.Plain), progress, snapshot.Session.Executable, token);
                var replaced = plan.OverwrittenCount == 0 ? string.Empty : $" · replaced {RemoteText.Count(plan.OverwrittenCount, "commit", "commits")}";
                return $"Force-pushed {plan.Target.LocalBranch} to {plan.RemoteBranch}{replaced}";
            })
        {
            Timeout = RemoteTimeouts.Network,
            Interrupted = () => RemoteCancels.Push(operation, plan.Target.Remote, progress),
            ReReadAfterInterrupt = true
        };

        return _runner.RunAsync(mutation, cancellationToken);
    }

    private async Task<ForcePushPlanResult> PlanAsync(RepositorySnapshot snapshot, CancellationToken token)
    {
        var session = snapshot.Session;
        var remotes = await _remotes.ListRemotesAsync(session.Root, session.Executable, token);
        var (target, refusal) = PushTargets.Resolve(snapshot.Status.Branch, remotes);
        if (target is null)
        {
            return new ForcePushPlanResult(null, refusal);
        }

        var tracking = $"refs/remotes/{target.Remote}/{target.RemoteBranch}";
        if (await _remotes.ReadRefAsync(session.Root, tracking, session.Executable, token) is not { } expected)
        {
            return new ForcePushPlanResult(null, $"{target.Remote}/{target.RemoteBranch} is not known here yet. Fetch, then try again.");
        }

        var (commits, total) = await _remotes.ReadOverwrittenAsync(session.Root, tracking, Limit, session.Executable, token);
        return new ForcePushPlanResult(new ForcePushPlan(target, tracking, expected, commits, total));
    }

    // The list the user saw was read against ExpectedId: if a fetch moved the tracking ref since, it is out of date.
    private async Task<string?> CheckAsync(ForcePushPlan plan, RepositorySnapshot snapshot, CancellationToken token)
    {
        if (Refusal(snapshot.Status) is { } refusal)
        {
            return refusal;
        }

        var now = await _remotes.ReadRefAsync(snapshot.Session.Root, plan.TrackingRef, snapshot.Session.Executable, token);
        return now == plan.ExpectedId
            ? null
            : $"{plan.RemoteBranch} moved since you checked what the force push would replace. Nothing was pushed; open Force push again.";
    }
}
