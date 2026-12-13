using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Changes;

/// <summary>A discard bound to the session and snapshot revision the user confirmed against.</summary>
/// <summary>Discard the unstaged changes to <paramref name="Paths"/> (one or more tracked files), as of the snapshot at <paramref name="Revision"/>.</summary>
public sealed record DiscardRequest(Guid SessionId, int Revision, IReadOnlyList<string> Paths)
{
    public DiscardRequest(Guid sessionId, int revision, string path)
        : this(sessionId, revision, [path])
    {
    }
}

/// <summary>Discard all: every change, conflicts included; untracked files only when <paramref name="IncludeUntracked"/>.</summary>
public sealed record DiscardAllRequest(Guid SessionId, int Revision, bool IncludeUntracked);

public interface IDiscardWorkflow
{
    Task<OperationOutcome> DiscardAsync(DiscardRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> DiscardAllAsync(DiscardAllRequest request, CancellationToken cancellationToken = default);
}

public sealed class DiscardWorkflow : IDiscardWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitDiscardService _discard;

    public DiscardWorkflow(MutationRunner runner, IGitDiscardService discard)
    {
        _runner = runner;
        _discard = discard;
    }

    /// <summary>Whether a file can be discarded: tracked, changed on disk, not in conflict.</summary>
    public static bool CanDiscard(GitFileStatus file) =>
        !file.IsUnmerged && file.WorkTreeState is GitFileState.Modified or GitFileState.Deleted;

    public Task<OperationOutcome> DiscardAsync(DiscardRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            "Discard changes",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Check(request, snapshot)),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                var backup = await _discard.DiscardAsync(session.Root, request.Paths, session.Executable, token);
                var what = request.Paths is [var only] ? only : $"{request.Paths.Count} files";
                return $"Discarded unstaged changes to {what}. To get them back: git stash apply {backup}";
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    public Task<OperationOutcome> DiscardAllAsync(DiscardAllRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            "Discard all changes",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(AllRefusal(snapshot.Status, request.IncludeUntracked)),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                var backup = await _discard.DiscardAllAsync(session.Root, request.IncludeUntracked, GitStash.BackupAllMessage, session.Executable, token);
                return AllMessage(snapshot.Status, request.IncludeUntracked, backup);
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>
    /// Why Discard all cannot run now, or null. A merge, rebase, cherry-pick or revert is aborted instead (that puts its
    /// files back and ends it); conflicts from restoring uncommitted changes are discarded like any other change.
    /// </summary>
    public static string? AllRefusal(GitRepositoryStatus status, bool includeUntracked)
    {
        if (status.Branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to go back to.";
        }

        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Abort it from the bar above instead; that puts the files back and ends it.";
        }

        return status.Files.Any(file => includeUntracked || !file.IsUntracked) ? null : "There are no changes to discard.";
    }

    /// <summary>"Discarded all changes · to get them back: git stash apply 1a2b3c4d5e", and where a restored stash still is.</summary>
    public static string AllMessage(GitRepositoryStatus status, bool includeUntracked, string? backup)
    {
        var parts = new List<string> { includeUntracked ? "Discarded all changes and untracked files" : "Discarded all changes" };
        if (backup is not null)
        {
            parts.Add($"to get them back: git stash apply {backup}");
        }

        if (status.Uncommitted is { HasStash: true } uncommitted)
        {
            parts.Add($"the stash '{uncommitted.StashMessage}' is still saved");
        }

        return string.Join(" · ", parts);
    }

    // All or nothing: one file that can't be discarded refuses the whole request.
    private static string? Check(DiscardRequest request, RepositorySnapshot snapshot) =>
        request.Paths.Count == 0 ? "There are no changes to discard." : request.Paths.Select(path => Check(path, snapshot)).FirstOrDefault(reason => reason is not null);

    private static string? Check(string path, RepositorySnapshot snapshot) =>
        snapshot.Find(path) switch
        {
            null => $"'{path}' is no longer listed. Review the current changes and try again.",
            { IsUnmerged: true } => $"'{path}' has merge conflicts. Resolve them in your merge tool first.",
            var file when !CanDiscard(file) => $"'{path}' has no tracked changes to discard.",
            _ => null
        };
}
