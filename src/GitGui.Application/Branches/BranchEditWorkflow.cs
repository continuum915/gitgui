using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

/// <summary>
/// Renames <paramref name="Name"/> to <paramref name="NewName"/>, bound to what the user saw: the session, the snapshot
/// revision and the branch's tip. If the branch moved before they confirm, nothing is renamed.
/// </summary>
public sealed record RenameBranchRequest(Guid SessionId, int Revision, string Name, string TipId, string NewName);

/// <summary>
/// Makes the local branch <paramref name="Name"/> track the remote-tracking branch <paramref name="RemoteBranch"/> ("origin/y"),
/// or stops it tracking anything when that is null.
/// </summary>
public sealed record SetUpstreamRequest(Guid SessionId, int Revision, string Name, string? RemoteBranch);

/// <summary>Edits to an existing local branch that leave HEAD and the working tree alone.</summary>
public interface IBranchEditWorkflow
{
    /// <summary>A read for the dialogs (the branch and the names around it); never takes the operation lock.</summary>
    Task<IReadOnlyList<GitBranch>> ListAsync(RepositorySnapshot snapshot, CancellationToken cancellationToken = default);

    Task<OperationOutcome> RenameAsync(RenameBranchRequest request, CancellationToken cancellationToken = default);

    /// <summary>Sets, changes or stops the upstream; allowed for a branch checked out in another worktree.</summary>
    Task<OperationOutcome> SetUpstreamAsync(SetUpstreamRequest request, CancellationToken cancellationToken = default);
}

public sealed class BranchEditWorkflow : IBranchEditWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitBranchService _reader;
    private readonly IGitBranchChangeService _writer;

    public BranchEditWorkflow(MutationRunner runner, IGitBranchService reader, IGitBranchChangeService writer)
    {
        _runner = runner;
        _reader = reader;
        _writer = writer;
    }

    public Task<IReadOnlyList<GitBranch>> ListAsync(RepositorySnapshot snapshot, CancellationToken cancellationToken = default) =>
        _reader.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);

    public Task<OperationOutcome> RenameAsync(RenameBranchRequest request, CancellationToken cancellationToken = default)
    {
        var newName = request.NewName.Trim();
        var caseOnly = false; // set by the precheck: -M only when the sole clash is the branch itself
        var plan = new MutationPlan(
            "Rename branch",
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                (var refusal, caseOnly) = await CheckRenameAsync(request, newName, snapshot, token);
                return refusal;
            },
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                await _writer.RenameAsync(session.Root, request.Name, newName, caseOnly, session.Executable, token);
                return $"Renamed {request.Name} to {newName}";
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    public Task<OperationOutcome> SetUpstreamAsync(SetUpstreamRequest request, CancellationToken cancellationToken = default)
    {
        var (name, remoteBranch) = (request.Name, request.RemoteBranch);
        var plan = new MutationPlan(
            remoteBranch is null ? "Stop tracking" : "Set upstream",
            request.SessionId,
            request.Revision,
            (snapshot, token) => CheckUpstreamAsync(request, snapshot, token),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                await _writer.SetUpstreamAsync(session.Root, name, remoteBranch, session.Executable, token);
                return remoteBranch is null ? $"{name} no longer tracks an upstream" : $"{name} now tracks {remoteBranch}";
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    private async Task<string?> CheckUpstreamAsync(SetUpstreamRequest request, RepositorySnapshot snapshot, CancellationToken token)
    {
        var (name, remoteBranch) = (request.Name, request.RemoteBranch);
        var branches = await _reader.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
        return BranchRefusals.Local(branches, name) switch
        {
            null => BranchRefusals.Gone(name),
            { Upstream: null } when remoteBranch is null => $"'{name}' does not track an upstream; nothing was changed.",
            _ when remoteBranch is not null && !branches.Any(branch => branch.IsRemote && branch.Name == remoteBranch) =>
                $"{remoteBranch} no longer exists. Fetch to update the remote branches.",
            { Upstream: { } upstream, UpstreamGone: false } when upstream == remoteBranch => $"'{name}' already tracks {upstream}; nothing was changed.",
            _ => null
        };
    }

    /// <summary>A refusal, or null and whether the rename only changes the letter case.</summary>
    private async Task<(string? Refusal, bool CaseOnly)> CheckRenameAsync(RenameBranchRequest request, string newName, RepositorySnapshot snapshot, CancellationToken token)
    {
        var name = request.Name;
        if (string.Equals(name, newName, StringComparison.Ordinal))
        {
            return ($"'{name}' already has that name; nothing was changed.", false);
        }

        // Git refuses too ("is being rebased"), but it would say so in its own words after the lock; say it up front.
        if (snapshot.Status is { InProgressOperation: GitOperationKind.Rebase, Operation.Branch: { } rebased } && rebased == name)
        {
            return ($"'{name}' is being rebased. Finish or abort the rebase from the bar above before renaming it.", false);
        }

        var session = snapshot.Session;
        if (!await _reader.IsValidNameAsync(session.Root, newName, session.Executable, token))
        {
            return (BranchRefusals.InvalidName(newName), false);
        }

        var branches = await _reader.ListAsync(session.Root, session.Executable, token);
        return BranchRefusals.Local(branches, name) switch
        {
            null => (BranchRefusals.Gone(name), false),
            var branch when branch.TipId != request.TipId => (BranchRefusals.Moved(name), false),
            _ when BranchRefusals.Local(branches, newName) is not null => (BranchRefusals.Taken(newName), false),
            _ => (null, IsCaseOnly(branches, name, newName))
        };
    }

    // Case-only, and no OTHER local branch has the new name in any case: then the only clash Git can see is the branch itself.
    private static bool IsCaseOnly(IEnumerable<GitBranch> branches, string name, string newName) =>
        BranchRename.IsCaseOnly(name, newName)
        && !branches.Any(branch => !branch.IsRemote && branch.Name != name && string.Equals(branch.Name, newName, StringComparison.OrdinalIgnoreCase));
}
