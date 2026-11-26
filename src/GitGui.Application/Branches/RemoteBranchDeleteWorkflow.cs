using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

/// <summary>
/// "Delete on origin…" as the user confirmed it: the remote, the branch's name there, and the tip the dialog showed (the
/// remote-tracking branch as last fetched), which is the push's lease.
/// </summary>
public sealed record RemoteBranchDeleteRequest(Guid SessionId, int Revision, string Remote, string Name, string TipId)
{
    /// <summary>Hears Git's progress reports while the push runs (any thread); null when nobody shows them.</summary>
    public IProgress<GitProgress>? Progress { get; init; }

    /// <summary>"origin/feature/x".</summary>
    public string FullName => $"{Remote}/{Name}";

    public string TrackingRef => $"refs/remotes/{Remote}/{Name}";
}

/// <summary>
/// What the dialog shows before the delete: the commits only that remote branch has (or why they could not be read), whether
/// it is the remote's default branch, and the local branches that track it.
/// </summary>
public sealed record RemoteBranchDeleteRead(GitBranchLoss? Loss, bool IsDefault, IReadOnlyList<GitBranch> TrackedBy, string? Problem = null, string? Details = null);

/// <summary>
/// How the delete went. <paramref name="Stale"/>: the lease refused it (someone pushed since the last fetch), nothing changed.
/// <paramref name="TrackedBy"/>: the local branches that track the remote branch, which stay.
/// </summary>
public sealed record RemoteBranchDeleteResult(OperationOutcome Outcome, bool Stale, IReadOnlyList<GitBranch> TrackedBy);

/// <summary>Deleting a branch on its remote.</summary>
public interface IRemoteBranchDeleteWorkflow
{
    /// <summary>A read for the dialog. Never takes the operation lock; cancellable.</summary>
    Task<RemoteBranchDeleteRead> LoadAsync(RepositorySnapshot snapshot, GitBranch remoteBranch, CancellationToken cancellationToken = default);

    Task<RemoteBranchDeleteResult> DeleteAsync(RemoteBranchDeleteRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// A leased <c>git push --delete</c> through the <see cref="MutationRunner"/>, with the push's progress and Cancel.
/// Always allowed (warn, don't restrict): the dialog names what is lost and the default branch.
/// </summary>
public sealed class RemoteBranchDeleteWorkflow : IRemoteBranchDeleteWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitBranchService _branches;
    private readonly IGitRemoteService _remotes;

    public RemoteBranchDeleteWorkflow(MutationRunner runner, IGitBranchService branches, IGitRemoteService remotes)
    {
        _runner = runner;
        _branches = branches;
        _remotes = remotes;
    }

    public async Task<RemoteBranchDeleteRead> LoadAsync(RepositorySnapshot snapshot, GitBranch remoteBranch, CancellationToken cancellationToken = default)
    {
        var session = snapshot.Session;
        var remote = remoteBranch.Remote ?? string.Empty;
        var name = remoteBranch.ShortName;
        try
        {
            var tracked = TrackedBy(await _branches.ListAsync(session.Root, session.Executable, cancellationToken), remoteBranch.Name);
            var isDefault = await IsDefaultAsync(snapshot, remote, name, cancellationToken);
            var loss = await _branches.OnlyHereAsync(session.Root, remoteBranch.FullRef, remoteBranch.TipId, session.Executable, cancellationToken);
            return new RemoteBranchDeleteRead(loss, isDefault, tracked);
        }
        catch (GitCommandException exception)
        {
            return new RemoteBranchDeleteRead(null, IsUsualDefault(name), [], exception.Message, exception.Details);
        }
    }

    public async Task<RemoteBranchDeleteResult> DeleteAsync(RemoteBranchDeleteRequest request, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<GitBranch> tracked = [];
        var stale = false;
        var progress = new RemoteProgressTracker(request.Progress);
        var plan = new MutationPlan(
            $"Delete on {request.Remote}",
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                (var refusal, tracked) = await CheckAsync(request, snapshot, token);
                return refusal;
            },
            async (snapshot, token) =>
            {
                try
                {
                    await _remotes.DeleteRemoteBranchAsync(snapshot.Session.Root, request.Remote, request.Name, request.TipId, progress, snapshot.Session.Executable, token);
                }
                catch (GitCommandException exception) when (exception.IsStaleLease)
                {
                    stale = true;
                    throw;
                }

                return Deleted(request, tracked);
            })
        {
            Timeout = RemoteTimeouts.Network,
            Interrupted = () => RemoteCancels.DeleteOnRemote(request.Remote, request.Name),
            ReReadAfterInterrupt = true
        };

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return new RemoteBranchDeleteResult(stale ? outcome with { Message = Stale(request) } : outcome, stale, tracked);
    }

    /// <summary>
    /// "Deleted feature/x on origin (it pointed at a1b2c3d4). The local feature/x still tracks it. To get it back, run:
    /// git push origin &lt;tip&gt;:refs/heads/feature/x".
    /// </summary>
    public static string Deleted(RemoteBranchDeleteRequest request, IReadOnlyList<GitBranch> tracked)
    {
        var tracking = tracked.Count switch
        {
            0 => string.Empty,
            1 => $" The local {tracked[0].Name} still tracks it.",
            _ => $" The local {string.Join(", ", tracked.Select(branch => branch.Name))} still track it."
        };
        return $"Deleted {request.Name} on {request.Remote} (it pointed at {request.TipId[..Math.Min(8, request.TipId.Length)]}).{tracking} To get it back, run: {RestoreCommand(request.Remote, request.Name, request.TipId)}";
    }

    public static string RestoreCommand(string remote, string name, string tipId) => $"git push {remote} {tipId}:refs/heads/{name}";

    /// <summary>The lease refused the delete: the remote branch is no longer where the last fetch left it.</summary>
    public static string Stale(RemoteBranchDeleteRequest request) =>
        $"Someone pushed to {request.FullName} since the last fetch, so it was not deleted. Fetch to see the new commits, then decide again.";

    // The remote's HEAD names its default branch; without one, a branch called main or master is taken to be it.
    private async Task<bool> IsDefaultAsync(RepositorySnapshot snapshot, string remote, string name, CancellationToken token)
    {
        var known = await _remotes.ReadDefaultBranchAsync(snapshot.Session.Root, remote, snapshot.Session.Executable, token);
        return known is null ? IsUsualDefault(name) : known == name;
    }

    private static bool IsUsualDefault(string name) => name is "main" or "master";

    private static GitBranch[] TrackedBy(IEnumerable<GitBranch> branches, string fullName) =>
        branches.Where(branch => !branch.IsRemote && branch.Upstream == fullName).ToArray();

    // Under the lock: the remote is still configured and the remote-tracking branch is still at the tip the dialog showed.
    private async Task<(string? Refusal, IReadOnlyList<GitBranch> Tracked)> CheckAsync(RemoteBranchDeleteRequest request, RepositorySnapshot snapshot, CancellationToken token)
    {
        var session = snapshot.Session;
        var remotes = await _remotes.ListRemotesAsync(session.Root, session.Executable, token);
        if (!remotes.Contains(request.Remote, StringComparer.Ordinal))
        {
            return ($"The remote {request.Remote} is no longer configured here, so nothing was deleted.", []);
        }

        var branches = await _branches.ListAsync(session.Root, session.Executable, token);
        var refusal = branches.FirstOrDefault(branch => branch.IsRemote && branch.FullRef == request.TrackingRef) switch
        {
            null => $"{request.FullName} is no longer known here (a fetch may have removed it), so nothing was deleted.",
            var branch when branch.TipId != request.TipId =>
                $"{request.FullName} moved since you opened the dialog (a fetch brought new commits), so nothing was deleted. Open Delete on {request.Remote} again to see them.",
            _ => null
        };
        return (refusal, TrackedBy(branches, request.FullName));
    }
}
