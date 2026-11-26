using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Worktrees;

/// <summary>Adds a worktree; <paramref name="OpenIt"/> opens it afterwards.</summary>
public sealed record AddWorktreeRequest(Guid SessionId, int Revision, GitWorktreeAdd Add, bool OpenIt);

/// <summary>Removes the worktree at <paramref name="Path"/> with the force the user confirmed. The open worktree is allowed.</summary>
public sealed record RemoveWorktreeRequest(Guid SessionId, int Revision, string Path, WorktreeRemoveForce Force);

public sealed record PruneWorktreesRequest(Guid SessionId, int Revision);

public interface IWorktreeChangeWorkflow
{
    /// <summary>Where a new worktree with this location and folder name would go, and whether it can go there.</summary>
    CreateTarget InspectTarget(string location, string folderName);

    /// <summary>Uncommitted work in a worktree, read when the Remove dialog opens; null when it cannot be read.</summary>
    Task<GitChangeCount?> ChangeCountAsync(string worktreePath, CancellationToken cancellationToken = default);

    Task<OperationOutcome> AddAsync(AddWorktreeRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> RemoveAsync(RemoveWorktreeRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> PruneAsync(PruneWorktreesRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Worktree writes as <see cref="MutationPlan"/>s, each prechecked against a fresh worktree list.</summary>
public sealed class WorktreeChangeWorkflow : IWorktreeChangeWorkflow
{
    public const string AddOperation = "Add worktree";
    public const string RemoveOperation = "Remove worktree";
    public const string PruneOperation = "Clean up worktrees";

    private readonly MutationRunner _runner;
    private readonly IGitWorktreeService _worktrees;
    private readonly IRepositoryOpenWorkflow _open;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitRepositoryCreateService _targets;

    public WorktreeChangeWorkflow(MutationRunner runner, IGitWorktreeService worktrees, IRepositoryOpenWorkflow open, IRepositorySessionService sessions, IGitRepositoryCreateService targets)
    {
        _runner = runner;
        _worktrees = worktrees;
        _open = open;
        _sessions = sessions;
        _targets = targets;
    }

    public CreateTarget InspectTarget(string location, string folderName) => _targets.InspectTarget(location, folderName);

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

    public async Task<OperationOutcome> AddAsync(AddWorktreeRequest request, CancellationToken cancellationToken = default)
    {
        var add = request.Add with { Path = request.Add.Path.Trim(), Branch = request.Add.Branch.Trim() };
        var name = FolderName(add.Path);
        var plan = new MutationPlan(AddOperation, request.SessionId, request.Revision,
            async (snapshot, token) => add.Mode == WorktreeBranchMode.Existing
                && (await ListAsync(snapshot, token)).FirstOrDefault(worktree => worktree.Branch == add.Branch) is { } holder
                    ? $"{add.Branch} is checked out in the worktree at {holder.Path}. Open that worktree instead."
                    : null,
            async (snapshot, token) =>
            {
                await _worktrees.AddAsync(snapshot.Session.Root, add, snapshot.Session.Executable, token);
                return $"Added worktree {name} · on {add.Branch}";
            });

        var added = await _runner.RunAsync(plan, cancellationToken);
        if (!added.IsSuccess || !request.OpenIt)
        {
            return added;
        }

        var opened = await _open.OpenAsync(add.Path, cancellationToken);
        return opened.IsSuccess
            ? OperationOutcome.Succeeded(AddOperation, added.Message, opened.Snapshot).WithWarnings(opened.WarningList)
            : OperationOutcome.Failed(AddOperation, $"{added.Message}, but it could not be opened: {opened.Message}", opened.Details, opened.Snapshot, writeCompleted: true);
    }

    public async Task<OperationOutcome> RemoveAsync(RemoveWorktreeRequest request, CancellationToken cancellationToken = default)
    {
        var (sessionId, revision) = (request.SessionId, request.Revision);
        if (_sessions.Current is { } current && current.Session.Id == sessionId && WorktreePaths.Same(current.Session.Root, request.Path))
        {
            // The open worktree: move the window to the main worktree first, then remove it from there.
            var main = (await _worktrees.ListAsync(current.Session.Root, current.Session.Executable, cancellationToken)).FirstOrDefault(worktree => worktree.IsMain);
            if (main is null || WorktreePaths.Same(main.Path, request.Path))
            {
                return OperationOutcome.Rejected(RemoveOperation, "The main worktree cannot be removed.");
            }

            var opened = await _open.OpenAsync(main.Path, cancellationToken);
            if (!opened.IsSuccess || opened.Snapshot is null)
            {
                return opened;
            }

            (sessionId, revision) = (opened.Snapshot.Session.Id, opened.Snapshot.Revision);
        }

        return await _runner.RunAsync(RemovePlan(request, sessionId, revision), cancellationToken);
    }

    public Task<OperationOutcome> PruneAsync(PruneWorktreesRequest request, CancellationToken cancellationToken = default)
    {
        var missing = 0;
        var plan = new MutationPlan(PruneOperation, request.SessionId, request.Revision,
            async (snapshot, token) =>
            {
                missing = (await ListAsync(snapshot, token)).Count(worktree => worktree is { IsMissing: true, IsLocked: false });
                return missing == 0 ? "No missing worktrees to clean up." : null;
            },
            async (snapshot, token) =>
            {
                await _worktrees.PruneAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
                return missing == 1 ? "Cleaned up 1 missing worktree" : $"Cleaned up {missing} missing worktrees";
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    private MutationPlan RemovePlan(RemoveWorktreeRequest request, Guid sessionId, int revision)
    {
        GitWorktree? target = null;
        return new MutationPlan(RemoveOperation, sessionId, revision,
            async (snapshot, token) =>
            {
                target = (await ListAsync(snapshot, token)).FirstOrDefault(worktree => WorktreePaths.Same(worktree.Path, request.Path));
                return target switch
                {
                    null => $"{request.Path} is no longer a worktree of this repository.",
                    { IsMain: true } => "The main worktree cannot be removed.",
                    _ => null
                };
            },
            async (snapshot, token) =>
            {
                await _worktrees.RemoveAsync(snapshot.Session.Root, target!.Path, request.Force, snapshot.Session.Executable, token);
                var kept = target.Branch is { } branch ? $" · branch {branch} is kept" : string.Empty;
                return $"Removed worktree {target.FolderName}{kept}";
            });
    }

    private Task<IReadOnlyList<GitWorktree>> ListAsync(RepositorySnapshot snapshot, CancellationToken token) =>
        _worktrees.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, token);

    private static string FolderName(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        return trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
    }
}
