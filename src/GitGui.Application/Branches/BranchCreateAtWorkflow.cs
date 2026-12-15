using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

/// <summary>
/// Creates the local branch <paramref name="Name"/> at the History commit <paramref name="CommitId"/>, starting from
/// <paramref name="Start"/> (the commit, or a tag or remote branch on its row). Bound to the session and snapshot revision the
/// user saw, and to the commit: a ref start that no longer points at it is refused.
/// </summary>
public sealed record CreateBranchAtRequest(Guid SessionId, int Revision, string Name, string CommitId, BranchStart Start)
{
    /// <summary>Track the remote start (ignored for a commit or tag start).</summary>
    public bool Track { get; init; }

    /// <summary>Also check the new branch out (as the picker's create, the dialog ticks it by default).</summary>
    public bool SwitchToIt { get; init; }

    /// <summary>With <see cref="SwitchToIt"/>: what to do with local changes that would block the switch.</summary>
    public SwitchStashChoice Stash { get; init; } = SwitchStashChoice.None;
}

/// <summary>Creates a branch at any commit from History.</summary>
public interface IBranchCreateAtWorkflow
{
    Task<OperationOutcome> CreateAtAsync(CreateBranchAtRequest request, CancellationToken cancellationToken = default);

    /// <summary>The changed files that would block switching to a branch at <paramref name="commitId"/>.</summary>
    Task<IReadOnlyList<GitFileStatus>> BlockersAsync(RepositorySnapshot snapshot, string commitId, CancellationToken cancellationToken = default);
}

public sealed class BranchCreateAtWorkflow : IBranchCreateAtWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitBranchService _reader;
    private readonly IGitBranchChangeService _writer;
    private readonly IGitRemoteService _refs;
    private readonly StashedSwitch _stashed;

    public BranchCreateAtWorkflow(MutationRunner runner, IGitBranchService reader, IGitBranchChangeService writer, IGitRemoteService refs, IGitStashChangeService stash)
    {
        _runner = runner;
        _reader = reader;
        _writer = writer;
        _refs = refs;
        _stashed = new StashedSwitch(reader, stash);
    }

    public Task<IReadOnlyList<GitFileStatus>> BlockersAsync(RepositorySnapshot snapshot, string commitId, CancellationToken cancellationToken = default) =>
        _stashed.BlockersAsync(snapshot, commitId, cancellationToken);

    public Task<OperationOutcome> CreateAtAsync(CreateBranchAtRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name.Trim();
        var track = request.Track && request.Start.IsRemote;
        var plan = new MutationPlan(
            "Create branch",
            request.SessionId,
            request.Revision,
            async (snapshot, token) => (request.SwitchToIt ? StashedSwitch.Refusal(request.Stash, snapshot) : null) ?? await CheckAsync(request, name, snapshot, token),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                var shortId = ShortId(request.CommitId);
                Task Create(CancellationToken t) => _writer.CreateAtAsync(session.Root, name, request.Start, track, request.SwitchToIt, session.Executable, t);
                if (!request.SwitchToIt)
                {
                    await Create(token);
                    return Created(name, shortId, switched: false, snapshot);
                }

                return await _stashed.RunAsync(request.Stash, name, snapshot, Create, $"Created {name} at {shortId} and switched to it", token);
            })
        {
            Interrupted = request.SwitchToIt && request.Stash.Stashes ? () => StashedSwitch.Interrupted(name) : null
        };

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>The toast: "Created y at a1b2c3d4 and switched to it · your 2 changes came with you", or "… You are still on main."</summary>
    public static string Created(string name, string shortId, bool switched, RepositorySnapshot before)
    {
        if (switched)
        {
            return $"Created {name} at {shortId} and switched to it{BranchRefusals.ChangesCame(before)}";
        }

        var branch = before.Status.Branch;
        return branch.IsDetached
            ? $"Created {name} at {shortId}. HEAD is still detached."
            : $"Created {name} at {shortId}. You are still on {branch.Head}.";
    }

    private async Task<string?> CheckAsync(CreateBranchAtRequest request, string name, RepositorySnapshot snapshot, CancellationToken token)
    {
        if (request.SwitchToIt && BranchRefusals.InProgress(snapshot) is { } busy)
        {
            return busy;
        }

        var session = snapshot.Session;
        if (!await _reader.IsValidNameAsync(session.Root, name, session.Executable, token))
        {
            return BranchRefusals.InvalidName(name);
        }

        var branches = await _reader.ListAsync(session.Root, session.Executable, token);
        if (BranchRefusals.Local(branches, name) is not null)
        {
            return BranchRefusals.Taken(name);
        }

        return request.Start.IsRef ? StartRefusal(request, await _refs.ReadRefAsync(session.Root, request.Start.Revision, session.Executable, token)) : null;
    }

    // A tag can be deleted and a remote branch pruned or moved by a fetch since History showed it on this row.
    private static string? StartRefusal(CreateBranchAtRequest request, string? startId)
    {
        var (start, shortId) = (request.Start, ShortId(request.CommitId));
        return startId switch
        {
            null when start.IsRemote => $"{start.Label} no longer exists. Fetch to update the remote branches; nothing was created.",
            null => $"The tag {start.Label} no longer exists. Start at {shortId} itself instead; nothing was created.",
            _ when !string.Equals(startId, request.CommitId, StringComparison.OrdinalIgnoreCase) =>
                $"{start.Label} no longer points at {shortId}. Reopen History and choose again; nothing was created.",
            _ => null
        };
    }

    private static string ShortId(string id) => BranchStart.Commit(id).Label;
}
