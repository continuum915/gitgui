using GitGui.Application.Logging;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Operations;

/// <summary>
/// The single path every repository-changing action takes: admission, captured-identity validation,
/// revalidation against disk, the write, and an honest outcome. Workflows supply only what differs.
/// </summary>
public sealed class MutationRunner
{
    private readonly IOperationCoordinator _coordinator;
    private readonly IRepositorySessionService _sessions;
    private readonly IAppLog _log;

    public MutationRunner(IOperationCoordinator coordinator, IRepositorySessionService sessions, IAppLog? log = null)
    {
        _coordinator = coordinator;
        _sessions = sessions;
        _log = log ?? NullAppLog.Instance;
    }

    public async Task<OperationOutcome> RunAsync(MutationPlan plan, CancellationToken cancellationToken = default)
    {
        var outcome = await RunCoreAsync(plan, cancellationToken);
        _log.LogOutcome(outcome);
        return outcome;
    }

    private async Task<OperationOutcome> RunCoreAsync(MutationPlan plan, CancellationToken cancellationToken)
    {
        using var lease = _coordinator.TryBegin(plan.Operation, cancellationToken, plan.Timeout);
        if (lease is null)
        {
            return OperationOutcome.Busy(plan.Operation);
        }

        try
        {
            var reviewed = ValidateCaptured(plan);
            if (reviewed.Rejection is not null)
            {
                return reviewed.Rejection;
            }

            var fresh = await RevalidateAsync(plan, reviewed.Snapshot!, lease);
            if (fresh.Rejection is not null)
            {
                return fresh.Rejection;
            }

            return await WriteAsync(plan, fresh.Snapshot!, lease);
        }
        catch (OperationCanceledException)
        {
            return await InterruptedAsync(plan, lease);
        }
    }

    // The action must target exactly the session and content the user reviewed.
    private (RepositorySnapshot? Snapshot, OperationOutcome? Rejection) ValidateCaptured(MutationPlan plan)
    {
        var current = _sessions.Current;
        if (current is null || current.Session.Id != plan.SessionId)
        {
            return (null, OperationOutcome.Rejected(plan.Operation, "That repository is no longer active. Review the current changes and try again."));
        }

        if (current.IsStale)
        {
            return (null, OperationOutcome.Rejected(plan.Operation, "Status is outdated. Refresh and review the changes before continuing.", current));
        }

        return current.Revision != plan.Revision
            ? (null, OperationOutcome.Rejected(plan.Operation, "The changes were updated after you reviewed them. Review the current list and try again.", current))
            : (current, null);
    }

    // Matching revisions do not prove the disk is unchanged: other tools can edit files or the index.
    private async Task<(RepositorySnapshot? Snapshot, OperationOutcome? Rejection)> RevalidateAsync(
        MutationPlan plan,
        RepositorySnapshot reviewed,
        OperationLease lease)
    {
        var refreshed = await _sessions.RefreshAsync(lease, lease.Token);
        if (!refreshed.IsSuccess || refreshed.Snapshot is null)
        {
            return (null, OperationOutcome.Failed(plan.Operation, $"Nothing was changed. {refreshed.Message}", refreshed.Details, refreshed.Snapshot));
        }

        if (refreshed.Snapshot.Revision != reviewed.Revision)
        {
            return (null, OperationOutcome.Rejected(plan.Operation, "Files changed outside the app since you reviewed them. Nothing was changed; review the updated list.", refreshed.Snapshot));
        }

        var refusal = await plan.Precheck(refreshed.Snapshot, lease.Token);
        return refusal is null
            ? (refreshed.Snapshot, null)
            : (null, OperationOutcome.Rejected(plan.Operation, refusal, refreshed.Snapshot));
    }

    private async Task<OperationOutcome> WriteAsync(MutationPlan plan, RepositorySnapshot snapshot, OperationLease lease)
    {
        string message;
        try
        {
            message = await plan.Write(snapshot, lease.Token);
        }
        catch (OperationCanceledException)
        {
            return await InterruptedAsync(plan, lease);
        }
        catch (Exception exception)
        {
            // Git may have partly applied the change; inspect state before reporting.
            _log.LogFailure(plan.Operation, exception);
            var inspected = await _sessions.RefreshAsync(lease, lease.Token);
            var git = exception as GitCommandException;

            // Git declining because of the repository's state changed nothing: a warning with its reason, not an error.
            return git is { IsRefusal: true }
                ? OperationOutcome.Rejected(plan.Operation, exception.Message, inspected.Snapshot ?? _sessions.Current) with { Details = git.Details }
                : OperationOutcome.Failed(plan.Operation, exception.Message, git?.Details, inspected.Snapshot ?? _sessions.Current) with { LockPath = git?.LockPath };
        }

        var refreshed = await _sessions.RefreshAsync(lease, lease.Token);
        return refreshed.IsSuccess
            ? OperationOutcome.Succeeded(plan.Operation, message, refreshed.Snapshot)
            : OperationOutcome.Failed(
                plan.Operation,
                $"{message} However, the status could not be re-read, so the list below may be outdated. Refresh before doing anything else; do not repeat the action.",
                refreshed.Details,
                refreshed.Snapshot,
                writeCompleted: true);
    }

    /// <summary>How long the status read after a cancel may take (the lease's own token is already cancelled).</summary>
    public static readonly TimeSpan ReReadLimit = TimeSpan.FromSeconds(30);

    // Killing Git does not roll anything back. A plan that knows what a cancel leaves says so and may re-read the status
    // (Git has exited by now, still under the lease); otherwise the outcome is unknown and writes wait for a refresh.
    private async Task<OperationOutcome> InterruptedAsync(MutationPlan plan, OperationLease lease)
    {
        var byUser = !lease.TimedOut && !_coordinator.IsShutDown;
        var notice = byUser ? plan.Interrupted?.Invoke() : null;
        if (notice is null)
        {
            _sessions.MarkStale();
            return OperationOutcome.Cancelled(
                plan.Operation,
                $"{plan.Operation} was {lease.InterruptionReason}. It may or may not have been applied; refresh to see the actual state.",
                _sessions.Current);
        }

        if (plan.ReReadAfterInterrupt)
        {
            using var limit = new CancellationTokenSource(ReReadLimit);
            var reread = await _sessions.RefreshAfterInterruptAsync(lease, limit.Token);
            if (reread.IsSuccess)
            {
                return Cancelled(plan, notice, notice.Message, reread.Snapshot);
            }
        }

        _sessions.MarkStale();
        return Cancelled(plan, notice, $"{notice.Message} Refresh to see the current state.", _sessions.Current);
    }

    private static OperationOutcome Cancelled(MutationPlan plan, Interruption notice, string message, RepositorySnapshot? snapshot) =>
        OperationOutcome.Cancelled(plan.Operation, message, snapshot) with { Details = notice.Details, SuggestsFetch = notice.SuggestsFetch };
}
