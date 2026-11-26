using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Merge;

/// <summary>Abort the operation the user saw in the bar; <paramref name="Kind"/> must still be the one in progress.</summary>
public sealed record AbortRequest(Guid SessionId, int Revision, GitOperationKind Kind);

public interface IAbortWorkflow
{
    Task<OperationOutcome> AbortAsync(AbortRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Aborts a paused merge, rebase, cherry-pick or revert, through the mutation runner.</summary>
public sealed class AbortWorkflow : IAbortWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitMergeService _merges;

    public AbortWorkflow(MutationRunner runner, IGitMergeService merges)
    {
        _runner = runner;
        _merges = merges;
    }

    public Task<OperationOutcome> AbortAsync(AbortRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            $"Abort {request.Kind.Noun()}",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(snapshot.Status.InProgressOperation == request.Kind
                ? null
                : $"There is no {request.Kind.Noun()} in progress any more. Nothing was changed."),
            async (snapshot, token) =>
            {
                await _merges.AbortAsync(snapshot.Session.Root, request.Kind, snapshot.Session.Executable, token);
                return Message(snapshot.Status);
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>"Merge aborted · main is back at a1b2c3d", naming where the branch went back to and a restored autostash.</summary>
    public static string Message(GitRepositoryStatus status)
    {
        var operation = status.Operation ?? new GitOperationProgress(status.InProgressOperation);
        var noun = operation.Kind.Noun();
        var aborted = char.ToUpperInvariant(noun[0]) + noun[1..] + " aborted";
        var branch = operation.Kind == GitOperationKind.Rebase ? operation.Branch : status.Branch.IsDetached ? null : status.Branch.Head;
        var back = operation.Kind == GitOperationKind.Rebase ? operation.OriginalHead : status.Branch.HeadId;
        var where = branch is not null && back is { Length: >= 7 } ? $" · {branch} is back at {back[..7]}" : string.Empty;
        return aborted + where + (operation.HasAutostash ? " · your stashed changes were put back" : string.Empty);
    }
}
