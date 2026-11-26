using GitGui.Application.Abstractions;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

public enum BranchesStatus
{
    Loaded,

    /// <summary>The repository changed while Git ran; the result must not be shown.</summary>
    Obsolete,

    Failed
}

public sealed record BranchesResult(BranchesStatus Status, IReadOnlyList<GitBranch>? Branches = null, string? Message = null, string? Details = null);

/// <summary>What a branch list was read against. Any change to the snapshot (commit, switch, fetch, file edit) makes it old.</summary>
public sealed record BranchScope(Guid SessionId, int Revision);

public interface IBranchWorkflow
{
    /// <summary>The scope of the currently open repository, or null when none is open.</summary>
    BranchScope? CurrentScope { get; }

    /// <summary>A read: it never takes the operation lock. Cancellation surfaces as OperationCanceledException.</summary>
    Task<BranchesResult> LoadAsync(BranchScope scope, CancellationToken cancellationToken = default);
}

public sealed class BranchWorkflow : IBranchWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IGitBranchService _branches;

    public BranchWorkflow(IRepositorySessionService sessions, IGitBranchService branches)
    {
        _sessions = sessions;
        _branches = branches;
    }

    public BranchScope? CurrentScope =>
        _sessions.Current is { } snapshot ? new BranchScope(snapshot.Session.Id, snapshot.Revision) : null;

    public async Task<BranchesResult> LoadAsync(BranchScope scope, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot || !Matches(snapshot, scope))
        {
            return new BranchesResult(BranchesStatus.Obsolete);
        }

        try
        {
            var list = await _branches.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);

            // The repository may have moved on while Git was running.
            return _sessions.Current is { } now && Matches(now, scope)
                ? new BranchesResult(BranchesStatus.Loaded, list)
                : new BranchesResult(BranchesStatus.Obsolete);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var details = exception is GitCommandException git ? git.Details : null;
            return new BranchesResult(BranchesStatus.Failed, Message: exception.Message, Details: details);
        }
    }

    private static bool Matches(RepositorySnapshot snapshot, BranchScope scope) =>
        snapshot.Session.Id == scope.SessionId && snapshot.Revision == scope.Revision;
}
