using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.Application.Remote;

/// <summary>
/// "Remove lock file…" after Git refused with "Unable to create '….lock': File exists": what
/// the warning shows, then the delete under the operation lock. Only a <c>.lock</c> file inside the repository's Git
/// folder is removed, and never while the app is running Git itself.
/// </summary>
public interface ILockFileWorkflow
{
    /// <summary>The file and its age for the warning, or why it cannot be removed.</summary>
    Task<LockFileCheck> CheckAsync(string lockPath, CancellationToken cancellationToken = default);

    /// <summary>Removes the file and re-reads the status.</summary>
    Task<OperationOutcome> RemoveAsync(LockFileRequest request, CancellationToken cancellationToken = default);
}

/// <summary>A lock file to remove, as Git printed it, bound to the session and revision the user was looking at.</summary>
public sealed record LockFileRequest(Guid SessionId, int Revision, string LockPath);

/// <summary>What the warning names: the file as shown (".git/index.lock") and its age; or the reason it is not offered.</summary>
public sealed record LockFileCheck(string Shown, string? Age, string? Refusal = null);

public sealed class LockFileWorkflow : ILockFileWorkflow
{
    public const string Operation = "Remove lock file";

    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IOperationCoordinator _coordinator;
    private readonly IGitLockFileService _files;
    private readonly TimeProvider _time;

    public LockFileWorkflow(
        MutationRunner runner,
        IRepositorySessionService sessions,
        IOperationCoordinator coordinator,
        IGitLockFileService files,
        TimeProvider? time = null)
    {
        _runner = runner;
        _sessions = sessions;
        _coordinator = coordinator;
        _files = files;
        _time = time ?? TimeProvider.System;
    }

    public async Task<LockFileCheck> CheckAsync(string lockPath, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new LockFileCheck(lockPath, null, "Open a repository first.");
        }

        if (_coordinator.ActiveOperation is { } running)
        {
            return new LockFileCheck(lockPath, null, $"{running} is running. Wait for it to finish: the lock file may be its own.");
        }

        var (path, refusal) = await ResolveAsync(snapshot, lockPath, cancellationToken);
        var shown = path is null ? lockPath : LockFilePath.Shown(path, snapshot.Session.Root);
        if (refusal is not null)
        {
            return new LockFileCheck(shown, null, refusal);
        }

        var written = _files.LastWritten(path!);
        return written is { } at
            ? new LockFileCheck(shown, AgeText(_time.GetUtcNow() - at))
            : new LockFileCheck(shown, null, Gone(shown));
    }

    public Task<OperationOutcome> RemoveAsync(LockFileRequest request, CancellationToken cancellationToken = default)
    {
        string? path = null;
        var plan = new MutationPlan(
            Operation,
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                (path, var refusal) = await ResolveAsync(snapshot, request.LockPath, token);
                return refusal ?? (_files.LastWritten(path!) is null ? Gone(LockFilePath.Shown(path!, snapshot.Session.Root)) : null);
            },
            async (snapshot, token) =>
            {
                await _files.DeleteAsync(path!, token);
                return $"Removed {LockFilePath.Shown(path!, snapshot.Session.Root)}. You can try again now.";
            });
        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>"less than a minute old", "12 minutes old", "3 hours old", "2 days old".</summary>
    public static string AgeText(TimeSpan age)
    {
        static string Count(int value, string unit) => $"{value} {unit}{(value == 1 ? "" : "s")} old";

        return age.TotalMinutes < 1 ? "less than a minute old"
            : age.TotalHours < 1 ? Count((int)age.TotalMinutes, "minute")
            : age.TotalDays < 1 ? Count((int)age.TotalHours, "hour")
            : Count((int)age.TotalDays, "day");
    }

    // The path as Git printed it, resolved against the root; refused unless it is a .lock file inside a Git folder.
    private async Task<(string? Path, string? Refusal)> ResolveAsync(RepositorySnapshot snapshot, string lockPath, CancellationToken token)
    {
        var root = snapshot.Session.Root;
        if (LockFilePath.Resolve(root, lockPath) is not { } path)
        {
            return (null, NotInside(lockPath));
        }

        if (!path.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
        {
            return (path, $"{LockFilePath.Shown(path, root)} is not a lock file (Git's lock files end in .lock), so the app will not remove it.");
        }

        var folders = await _files.GitFoldersAsync(root, snapshot.Session.Executable, token);
        var inside = folders.Select(folder => LockFilePath.Resolve(root, folder))
            .Any(folder => folder is not null && LockFilePath.IsInside(path, folder));
        return inside ? (path, null) : (path, NotInside(LockFilePath.Shown(path, root)));
    }

    private static string NotInside(string shown) =>
        $"{shown} is not inside this repository's Git folder, so the app will not remove it.";

    private static string Gone(string shown) => $"{shown} is no longer there, so there is nothing to remove. You can try again now.";
}
