using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Rebase;

/// <summary>
/// Continue or skip the step the user saw in the bar: <paramref name="Kind"/> must still be in progress, at
/// <paramref name="CommitId"/> when the bar knew which commit it was.
/// </summary>
public sealed record OperationStepRequest(Guid SessionId, int Revision, GitOperationKind Kind, string? CommitId = null);

public interface IContinueWorkflow
{
    /// <summary><c>git rebase|cherry-pick|revert --continue</c>, keeping each commit's message.</summary>
    Task<RebaseRun> ContinueAsync(OperationStepRequest request, CancellationToken cancellationToken = default);

    /// <summary><c>git rebase|cherry-pick|revert --skip</c>: the current commit is left out.</summary>
    Task<RebaseRun> SkipAsync(OperationStepRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Continue and Skip for a paused rebase, cherry-pick or revert, through the mutation runner.</summary>
public sealed class ContinueWorkflow : IContinueWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitRebaseService _rebases;

    public ContinueWorkflow(MutationRunner runner, IGitRebaseService rebases)
    {
        _runner = runner;
        _rebases = rebases;
    }

    public Task<RebaseRun> ContinueAsync(OperationStepRequest request, CancellationToken cancellationToken = default) =>
        RunAsync(request, "Continue", _rebases.ContinueAsync, cancellationToken);

    public Task<RebaseRun> SkipAsync(OperationStepRequest request, CancellationToken cancellationToken = default) =>
        RunAsync(request, "Skip", _rebases.SkipAsync, cancellationToken);

    /// <summary>Why the step cannot run from this state, or null: the operation the user saw is no longer the one in progress.</summary>
    public static string? Refusal(GitRepositoryStatus status, OperationStepRequest request)
    {
        if (request.Kind is not (GitOperationKind.Rebase or GitOperationKind.CherryPick or GitOperationKind.Revert)
            || status.InProgressOperation != request.Kind)
        {
            return $"There is no {request.Kind.Noun()} in progress any more. Nothing was changed.";
        }

        return request.CommitId is { } seen && status.Operation?.CurrentCommitId is { } now && seen != now
            ? $"The {request.Kind.Noun()} moved on since you looked. Nothing was changed; check the bar again."
            : null;
    }

    /// <summary>
    /// The toast for a finished or stopped step: as the rebase dialog's, or "Cherry-picked a1b2c3d" / "Reverted a1b2c3d".
    /// A Skip that finished names the commit it left out instead, since that commit was not applied.
    /// </summary>
    public static string Message(RebaseResult result, GitOperationProgress operation, bool skipped = false)
    {
        if (result.Outcome is RebaseOutcome.Stopped or RebaseOutcome.EditStopped)
        {
            return RebaseMessages.Stopped(result, operation.Kind);
        }

        if (result.Outcome == RebaseOutcome.Empty)
        {
            return RebaseMessages.Empty(operation);
        }

        if (skipped)
        {
            return RebaseMessages.Skipped(operation);
        }

        return operation.Kind switch
        {
            GitOperationKind.Rebase => RebaseMessages.Message(result, operation.Branch ?? "detached HEAD", operation.Onto ?? "the new base"),
            GitOperationKind.CherryPick => $"Cherry-picked {operation.Source ?? "the commit"}",
            _ => $"Reverted {operation.Source ?? "the commit"}"
        };
    }

    private async Task<RebaseRun> RunAsync(
        OperationStepRequest request,
        string verb,
        Func<string, GitOperationKind, GitExecutableInfo, CancellationToken, Task<RebaseResult>> step,
        CancellationToken cancellationToken)
    {
        RebaseResult? result = null;
        var plan = new MutationPlan(
            $"{verb} {request.Kind.Noun()}",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Refusal(snapshot.Status, request)),
            async (snapshot, token) =>
            {
                var operation = snapshot.Status.Operation ?? new GitOperationProgress(request.Kind);
                result = await step(snapshot.Session.Root, request.Kind, snapshot.Session.Executable, token);
                return Message(result, operation, skipped: verb == "Skip");
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return new RebaseRun(result is null ? outcome : outcome.WithWarnings(RebaseMessages.Warnings(result)), result);
    }
}
