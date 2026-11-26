using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

/// <summary>
/// A delete bound to what the user confirmed: the branch name AND the commit it pointed at. <paramref name="Force"/> runs
/// <c>git branch -D</c>, which only the force-delete dialog (the commits it leaves unreachable, listed) asks for.
/// </summary>
public sealed record DeleteBranchRequest(Guid SessionId, int Revision, string Name, string TipId, bool Force = false);

/// <summary>The commits only the branch has, or why they could not be read (<paramref name="Problem"/>, with Git's text).</summary>
public sealed record BranchLossRead(GitBranchLoss? Loss, string? Problem = null, string? Details = null);

/// <summary>
/// How a delete went. <paramref name="GitRefused"/>: the prechecks passed and Git itself declined (for <c>-d</c>, usually
/// commits not merged into the upstream or HEAD); nothing changed, and the force delete may be offered.
/// </summary>
public sealed record BranchDeleteResult(OperationOutcome Outcome, bool GitRefused);

/// <summary>Deleting a local branch, plain or forced.</summary>
public interface IBranchDeleteWorkflow
{
    /// <summary>A read for the dialog: the commits deleting the branch leaves unreachable. Never takes the operation lock.</summary>
    Task<BranchLossRead> LoadLossAsync(RepositorySnapshot snapshot, string name, string tipId, CancellationToken cancellationToken = default);

    Task<BranchDeleteResult> DeleteAsync(DeleteBranchRequest request, CancellationToken cancellationToken = default);
}

public sealed class BranchDeleteWorkflow : IBranchDeleteWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitBranchService _reader;
    private readonly IGitBranchChangeService _writer;

    public BranchDeleteWorkflow(MutationRunner runner, IGitBranchService reader, IGitBranchChangeService writer)
    {
        _runner = runner;
        _reader = reader;
        _writer = writer;
    }

    public async Task<BranchLossRead> LoadLossAsync(RepositorySnapshot snapshot, string name, string tipId, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = snapshot.Session;
            return new BranchLossRead(await _reader.OnlyHereAsync(session.Root, name, tipId, session.Executable, cancellationToken));
        }
        catch (GitCommandException exception)
        {
            return new BranchLossRead(null, exception.Message, exception.Details);
        }
    }

    public async Task<BranchDeleteResult> DeleteAsync(DeleteBranchRequest request, CancellationToken cancellationToken = default)
    {
        var unreachable = 0; // set by the precheck of a force delete: what the toast reports
        var wrote = false; // the prechecks passed and Git ran: a rejection after this is Git's own refusal
        var plan = new MutationPlan(
            request.Force ? "Force delete branch" : "Delete branch",
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                (var refusal, unreachable) = await CheckDeleteAsync(request, snapshot, token);
                return refusal;
            },
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                wrote = true;
                if (request.Force)
                {
                    await _writer.ForceDeleteAsync(session.Root, request.Name, session.Executable, token);
                }
                else
                {
                    await _writer.DeleteMergedAsync(session.Root, request.Name, session.Executable, token);
                }

                return Deleted(request, unreachable);
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return new BranchDeleteResult(outcome, wrote && outcome.Status == OperationStatus.Rejected);
    }

    /// <summary>"Deleted branch x (it pointed at a1b2c3d4; 3 commits now unreachable). To get it back, run: git branch x &lt;tip&gt;".</summary>
    public static string Deleted(DeleteBranchRequest request, int unreachable)
    {
        var lost = unreachable switch
        {
            0 => string.Empty,
            1 => "; 1 commit now unreachable",
            var count => $"; {count} commits now unreachable"
        };
        return $"Deleted branch {request.Name} (it pointed at {request.TipId[..Math.Min(8, request.TipId.Length)]}{lost}). To get it back, run: git branch {request.Name} {request.TipId}";
    }

    // A refusal, or null and (for a force delete) how many commits only this branch has, read again under the lock.
    private async Task<(string? Refusal, int Unreachable)> CheckDeleteAsync(DeleteBranchRequest request, RepositorySnapshot snapshot, CancellationToken token)
    {
        var session = snapshot.Session;
        var branches = await _reader.ListAsync(session.Root, session.Executable, token);
        var name = request.Name;
        var refusal = BranchRefusals.Local(branches, name) switch
        {
            null => BranchRefusals.Gone(name),
            { IsCurrent: true } => $"'{name}' is the branch you are on. Switch to another branch before deleting it.",
            { WorktreePath: { } path } => $"'{name}' is checked out in another worktree ({path}), so it cannot be deleted.",
            var branch when branch.TipId != request.TipId => BranchRefusals.Moved(name),
            _ => null
        };
        if (refusal is not null || !request.Force)
        {
            return (refusal, 0);
        }

        // Only for the toast's count: if it can't be read, the delete still runs and the toast leaves the count out.
        var read = await LoadLossAsync(snapshot, name, request.TipId, token);
        return (null, read.Loss?.Count ?? 0);
    }
}
