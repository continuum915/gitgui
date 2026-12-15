using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

/// <summary>A switch bound to the session and snapshot revision the user was looking at.</summary>
public sealed record SwitchBranchRequest(Guid SessionId, int Revision, string BranchName)
{
    /// <summary>What to do with local changes that would block the switch (the user's answer to the dialog).</summary>
    public SwitchStashChoice Stash { get; init; } = SwitchStashChoice.None;
}

/// <summary>Creates a branch at the current HEAD; <paramref name="SwitchToIt"/> also checks it out.</summary>
public sealed record CreateBranchRequest(Guid SessionId, int Revision, string Name, bool SwitchToIt);

/// <summary>
/// Checks out a remote-tracking branch ("origin/feature/x") as the new local branch <paramref name="LocalName"/>, tracking it.
/// When a local branch already tracks it, that branch is switched to instead and no second copy is made.
/// </summary>
public sealed record CheckOutRemoteRequest(Guid SessionId, int Revision, string RemoteBranch, string LocalName)
{
    /// <summary>What to do with local changes that would block the switch.</summary>
    public SwitchStashChoice Stash { get; init; } = SwitchStashChoice.None;
}

public interface IBranchChangeWorkflow
{
    Task<OperationOutcome> SwitchAsync(SwitchBranchRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> CreateAsync(CreateBranchRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> CheckOutRemoteAsync(CheckOutRemoteRequest request, CancellationToken cancellationToken = default);

    /// <summary>The changed files that would block switching to the local branch <paramref name="branchName"/>.</summary>
    Task<IReadOnlyList<GitFileStatus>> BlockersAsync(RepositorySnapshot snapshot, string branchName, CancellationToken cancellationToken = default);

    /// <summary>The changed files that would block checking out <paramref name="remoteBranch"/> ("origin/x"), or the local branch that already tracks it.</summary>
    Task<IReadOnlyList<GitFileStatus>> RemoteBlockersAsync(RepositorySnapshot snapshot, string remoteBranch, CancellationToken cancellationToken = default);
}

public sealed class BranchChangeWorkflow : IBranchChangeWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitBranchService _reader;
    private readonly IGitBranchChangeService _writer;
    private readonly StashedSwitch _stashed;

    public BranchChangeWorkflow(MutationRunner runner, IGitBranchService reader, IGitBranchChangeService writer, IGitStashChangeService stash)
    {
        _runner = runner;
        _reader = reader;
        _writer = writer;
        _stashed = new StashedSwitch(reader, stash);
    }

    public Task<IReadOnlyList<GitFileStatus>> BlockersAsync(RepositorySnapshot snapshot, string branchName, CancellationToken cancellationToken = default) =>
        _stashed.BlockersAsync(snapshot, $"refs/heads/{branchName}", cancellationToken);

    public async Task<IReadOnlyList<GitFileStatus>> RemoteBlockersAsync(RepositorySnapshot snapshot, string remoteBranch, CancellationToken cancellationToken = default)
    {
        var branches = await _reader.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);
        var target = branches.FirstOrDefault(branch => !branch.IsRemote && branch.Upstream == remoteBranch) is { } local
            ? $"refs/heads/{local.Name}"
            : $"refs/remotes/{remoteBranch}";
        return await _stashed.BlockersAsync(snapshot, target, cancellationToken);
    }

    public Task<OperationOutcome> SwitchAsync(SwitchBranchRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            "Switch branch",
            request.SessionId,
            request.Revision,
            async (snapshot, token) => StashedSwitch.Refusal(request.Stash, snapshot) ?? await CheckSwitchAsync(request.BranchName, snapshot, token),
            (snapshot, token) =>
            {
                var session = snapshot.Session;
                var name = request.BranchName;
                return _stashed.RunAsync(request.Stash, name, snapshot, t => _writer.SwitchAsync(session.Root, name, session.Executable, t), $"Switched to {name}", token);
            })
        {
            Interrupted = Stashing(request.Stash, request.BranchName)
        };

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
                if (StashedSwitch.Refusal(request.Stash, snapshot) is { } unstashable)
                {
                    return unstashable;
                }

                (var refusal, tracking) = await CheckRemoteAsync(request.RemoteBranch, name, snapshot, token);
                return refusal;
            },
            (snapshot, token) =>
            {
                var session = snapshot.Session;
                if (tracking is { } local)
                {
                    return _stashed.RunAsync(request.Stash, local, snapshot, t => _writer.SwitchAsync(session.Root, local, session.Executable, t), $"Switched to {local}", token);
                }

                return _stashed.RunAsync(
                    request.Stash,
                    name,
                    snapshot,
                    t => _writer.CheckOutRemoteAsync(session.Root, name, request.RemoteBranch, session.Executable, t),
                    $"Created {name} from {request.RemoteBranch} and switched to it",
                    token);
            })
        {
            Interrupted = Stashing(request.Stash, name)
        };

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

    // A cancel while stashing may leave the changes in the stash: say where to look. Without a stash, the generic text.
    private static Func<Interruption>? Stashing(SwitchStashChoice stash, string target) =>
        !stash.Stashes ? null : () => StashedSwitch.Interrupted(target);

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
