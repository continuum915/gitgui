using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

/// <summary>A switch bound to the session and snapshot revision the user was looking at.</summary>
public sealed record SwitchBranchRequest(Guid SessionId, int Revision, string BranchName);

/// <summary>Creates a branch at the current HEAD; <paramref name="SwitchToIt"/> also checks it out.</summary>
public sealed record CreateBranchRequest(Guid SessionId, int Revision, string Name, bool SwitchToIt);

/// <summary>
/// Checks out a remote-tracking branch ("origin/feature/x") as the new local branch <paramref name="LocalName"/>, tracking it.
/// When a local branch already tracks it, that branch is switched to instead and no second copy is made.
/// </summary>
public sealed record CheckOutRemoteRequest(Guid SessionId, int Revision, string RemoteBranch, string LocalName);

public interface IBranchChangeWorkflow
{
    Task<OperationOutcome> SwitchAsync(SwitchBranchRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> CreateAsync(CreateBranchRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> CheckOutRemoteAsync(CheckOutRemoteRequest request, CancellationToken cancellationToken = default);
}

public sealed class BranchChangeWorkflow : IBranchChangeWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitBranchService _reader;
    private readonly IGitBranchChangeService _writer;

    public BranchChangeWorkflow(MutationRunner runner, IGitBranchService reader, IGitBranchChangeService writer)
    {
        _runner = runner;
        _reader = reader;
        _writer = writer;
    }

    public Task<OperationOutcome> SwitchAsync(SwitchBranchRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            "Switch branch",
            request.SessionId,
            request.Revision,
            (snapshot, token) => CheckSwitchAsync(request.BranchName, snapshot, token),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                await _writer.SwitchAsync(session.Root, request.BranchName, session.Executable, token);
                return SwitchedMessage(request.BranchName, snapshot);
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    public Task<OperationOutcome> CreateAsync(CreateBranchRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name.Trim();
        var plan = new MutationPlan(
            "Create branch",
            request.SessionId,
            request.Revision,
            (snapshot, token) => CheckCreateAsync(name, request.SwitchToIt, snapshot, token),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                await _writer.CreateAsync(session.Root, name, request.SwitchToIt, session.Executable, token);
                return CreatedMessage(name, request.SwitchToIt, snapshot);
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    public Task<OperationOutcome> CheckOutRemoteAsync(CheckOutRemoteRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.LocalName.Trim();
        string? tracking = null; // set by the precheck when a local branch already tracks the remote one
        var plan = new MutationPlan(
            "Check out remote branch",
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                (var refusal, tracking) = await CheckRemoteAsync(request.RemoteBranch, name, snapshot, token);
                return refusal;
            },
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                if (tracking is { } local)
                {
                    await _writer.SwitchAsync(session.Root, local, session.Executable, token);
                    return SwitchedMessage(local, snapshot);
                }

                await _writer.CheckOutRemoteAsync(session.Root, name, request.RemoteBranch, session.Executable, token);
                return $"Created {name} from {request.RemoteBranch} and switched to it{BranchRefusals.ChangesCame(snapshot)}";
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>A refusal, or the local branch that already tracks the remote one (switched to instead), or neither.</summary>
    private async Task<(string? Refusal, string? Tracking)> CheckRemoteAsync(string remoteBranch, string name, RepositorySnapshot snapshot, CancellationToken token)
    {
        if (BranchRefusals.InProgress(snapshot) is { } busy)
        {
            return (busy, null);
        }

        var session = snapshot.Session;
        var branches = await _reader.ListAsync(session.Root, session.Executable, token);
        if (!branches.Any(branch => branch.IsRemote && branch.Name == remoteBranch))
        {
            return ($"{remoteBranch} no longer exists. Fetch to update the remote branches.", null);
        }

        if (branches.FirstOrDefault(branch => !branch.IsRemote && branch.Upstream == remoteBranch) is { } local)
        {
            return (SwitchRefusal(local), local.Name);
        }

        if (!await _reader.IsValidNameAsync(session.Root, name, session.Executable, token))
        {
            return (BranchRefusals.InvalidName(name), null);
        }

        return BranchRefusals.Local(branches, name) is null ? (null, null) : (BranchRefusals.Taken(name), null);
    }

    private static string CreatedMessage(string name, bool switched, RepositorySnapshot before)
    {
        if (!switched)
        {
            return $"Created branch '{name}' at the current commit. You are still on '{before.Status.Branch.Head}'.";
        }

        return $"Created and switched to {name}{BranchRefusals.ChangesCame(before)}";
    }

    private async Task<string?> CheckCreateAsync(string name, bool switchToIt, RepositorySnapshot snapshot, CancellationToken token)
    {
        var session = snapshot.Session;
        if (snapshot.Status.Branch.IsUnborn)
        {
            return "This repository has no commits yet. Make a first commit before creating a branch.";
        }

        if (switchToIt && BranchRefusals.InProgress(snapshot) is { } busy)
        {
            return busy;
        }

        if (!await _reader.IsValidNameAsync(session.Root, name, session.Executable, token))
        {
            return BranchRefusals.InvalidName(name);
        }

        var existing = await _reader.ListAsync(session.Root, session.Executable, token);
        return BranchRefusals.Local(existing, name) is null ? null : BranchRefusals.Taken(name);
    }

    // Git decides about local changes; this only reports honestly what that means for the user.
    private static string SwitchedMessage(string name, RepositorySnapshot before) => $"Switched to {name}{BranchRefusals.ChangesCame(before)}";

    private async Task<string?> CheckSwitchAsync(string name, RepositorySnapshot snapshot, CancellationToken token)
    {
        if (BranchRefusals.InProgress(snapshot) is { } busy)
        {
            return busy;
        }

        var branches = await _reader.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
        return BranchRefusals.Local(branches, name) is { } target
            ? SwitchRefusal(target)
            : BranchRefusals.Gone(name);
    }

    private static string? SwitchRefusal(GitBranch target) => target switch
    {
        { IsCurrent: true } => $"'{target.Name}' is already checked out.",
        { WorktreePath: { } path } => $"'{target.Name}' is checked out in another worktree ({path}). Open that worktree, or choose another branch.",
        _ => null
    };
}
