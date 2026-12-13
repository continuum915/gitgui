using GitGui.Application.Abstractions;
using GitGui.Application.Branches;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Worktrees;

/// <summary>The clone's worktrees as read against <paramref name="Status"/>'s scope; never shown when <see cref="BranchesStatus.Obsolete"/>.</summary>
public sealed record WorktreesResult(BranchesStatus Status, IReadOnlyList<GitWorktree>? Worktrees = null, string? Message = null, string? Details = null);

public interface IWorktreeWorkflow
{
    /// <summary>The scope of the open repository (session and revision), or null when none is open.</summary>
    BranchScope? CurrentScope { get; }

    /// <summary>A read: it never takes the operation lock. Cancellation surfaces as OperationCanceledException.</summary>
    Task<WorktreesResult> LoadAsync(BranchScope scope, CancellationToken cancellationToken = default);

    /// <summary>Uncommitted work in one worktree, or null when it cannot be read (a missing folder, say).</summary>
    Task<GitChangeCount?> ChangeCountAsync(string worktreePath, CancellationToken cancellationToken = default);

    /// <summary>The base and each worktree branch's distance from it, or null when there is no base or it cannot be read.</summary>
    Task<GitBaseDistances?> BaseDistancesAsync(IReadOnlyList<GitWorktree> worktrees, CancellationToken cancellationToken = default);

    /// <summary>The main worktree of the clone <paramref name="path"/> belongs to (its identity), or null when Git cannot say.</summary>
    Task<string?> MainWorktreeOfAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Every worktree of the clone <paramref name="path"/> belongs to, main first, or null when Git cannot say (or no Git is known yet).</summary>
    Task<IReadOnlyList<GitWorktree>?> ListOfAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>Reads the clone's worktrees for the sidebar, the repository menu and the dialogs.</summary>
public sealed class WorktreeWorkflow : IWorktreeWorkflow
{
    /// <summary>Change counts are read for at most this many worktrees.</summary>
    public const int CountLimit = 20;

    private readonly IRepositorySessionService _sessions;
    private readonly IGitWorktreeService _worktrees;

    public WorktreeWorkflow(IRepositorySessionService sessions, IGitWorktreeService worktrees)
    {
        _sessions = sessions;
        _worktrees = worktrees;
    }

    public BranchScope? CurrentScope =>
        _sessions.Current is { } snapshot ? new BranchScope(snapshot.Session.Id, snapshot.Revision) : null;

    public async Task<WorktreesResult> LoadAsync(BranchScope scope, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot || !Matches(snapshot, scope))
        {
            return new WorktreesResult(BranchesStatus.Obsolete);
        }

        try
        {
            var list = await _worktrees.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);
            return _sessions.Current is { } now && Matches(now, scope)
                ? new WorktreesResult(BranchesStatus.Loaded, list)
                : new WorktreesResult(BranchesStatus.Obsolete);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new WorktreesResult(BranchesStatus.Failed, Message: exception.Message, Details: (exception as GitCommandException)?.Details);
        }
    }

    public async Task<GitChangeCount?> ChangeCountAsync(string worktreePath, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return null;
        }

        try
        {
            return await _worktrees.ChangeCountAsync(worktreePath, snapshot.Session.Executable, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    public async Task<GitBaseDistances?> BaseDistancesAsync(IReadOnlyList<GitWorktree> worktrees, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return null;
        }

        // Older Git counts one branch per call, so it gets the same cap as the change counts.
        var branches = worktrees.Where(worktree => worktree is { Branch: not null, IsMissing: false, IsBare: false }).Select(worktree => worktree.Branch!).Distinct().ToArray();
        var executable = snapshot.Session.Executable;
        var counted = GitBaseDistance.CanCountInOneCall(executable.Version) ? branches : branches.Take(CountLimit).ToArray();
        try
        {
            var main = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Branch;
            return await _worktrees.BaseDistancesAsync(snapshot.Session.Root, main, counted, executable, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    public async Task<string?> MainWorktreeOfAsync(string path, CancellationToken cancellationToken = default) =>
        (await ListOfAsync(path, cancellationToken))?.FirstOrDefault(worktree => worktree.IsMain)?.Path;

    public async Task<IReadOnlyList<GitWorktree>?> ListOfAsync(string path, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return null;
        }

        try
        {
            return await _worktrees.ListAsync(path, snapshot.Session.Executable, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    private static bool Matches(RepositorySnapshot snapshot, BranchScope scope) =>
        snapshot.Session.Id == scope.SessionId && snapshot.Revision == scope.Revision;
}

/// <summary>Compares folder paths as Git and Windows print them (slashes either way, any case, trailing separator or not).</summary>
public static class WorktreePaths
{
    public static bool Same(string? left, string? right) =>
        left is not null && right is not null && string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');
}
