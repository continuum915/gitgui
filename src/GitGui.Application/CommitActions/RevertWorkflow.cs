using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Rebase;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.CommitActions;

/// <summary>Revert what the dialog showed: <paramref name="HeadId"/> is where HEAD was when it was read, so the run refuses if it moved.</summary>
public sealed record RevertIntent(Guid SessionId, int Revision, RevertRequest Revert, string HeadId);

/// <summary>The revert preview and the commit's files (against its first parent), or why there is none. A read.</summary>
public sealed record RevertRead(RevertPreview? Preview, IReadOnlyList<GitCommitFile> Files, string? Problem = null, string? Details = null);

public interface IRevertWorkflow
{
    /// <summary>What reverting <paramref name="commitId"/> on HEAD would do, with the commit's files. A read: no lock.</summary>
    Task<RevertRead> PreviewAsync(string commitId, CancellationToken cancellationToken = default);

    Task<RebaseRun> RevertAsync(RevertIntent intent, CancellationToken cancellationToken = default);
}

/// <summary>
/// Revert a History commit with a new commit that undoes it: the confirmation's read without
/// the lock, and the run as a mutation whose stale check refuses when HEAD moved since the preview.
/// </summary>
public sealed class RevertWorkflow : IRevertWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitCommitActionService _actions;
    private readonly IGitHistoryService _history;

    public RevertWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitCommitActionService actions, IGitHistoryService history)
    {
        _runner = runner;
        _sessions = sessions;
        _actions = actions;
        _history = history;
    }

    public async Task<RevertRead> PreviewAsync(string commitId, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new RevertRead(null, [], "Open a repository first.");
        }

        var session = snapshot.Session;
        try
        {
            var preview = await _actions.PreviewRevertAsync(session.Root, commitId, session.Executable, cancellationToken);
            var details = await _history.GetDetailsAsync(session.Root, preview.Commit.Id, session.Executable, cancellationToken);
            return new RevertRead(preview, details.Files);
        }
        catch (GitCommandException exception)
        {
            return new RevertRead(null, [], exception.Message, exception.Details);
        }
    }

    public async Task<RebaseRun> RevertAsync(RevertIntent intent, CancellationToken cancellationToken = default)
    {
        RebaseResult? result = null;
        var commit = ShortId(intent.Revert.CommitId);
        var plan = new MutationPlan(
            "Revert",
            intent.SessionId,
            intent.Revision,
            (snapshot, _) => Task.FromResult(Check(intent, snapshot.Status)),
            async (snapshot, token) =>
            {
                result = await _actions.RevertAsync(snapshot.Session.Root, intent.Revert, snapshot.Session.Executable, token);
                return Message(result, commit, RebaseWorkflow.Current(snapshot.Status.Branch));
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        if (result is null)
        {
            return new RebaseRun(outcome, null);
        }

        // The new commit's id is known only once the status is read again after the write.
        if (outcome.IsSuccess && result.Outcome == RebaseOutcome.Replayed && outcome.Snapshot?.Status.Branch.HeadId is { } added)
        {
            outcome = outcome with { Message = Message(result, commit, string.Empty, added) };
        }

        return new RebaseRun(outcome.WithWarnings(RebaseMessages.Warnings(result)), result);
    }

    /// <summary>Why a revert cannot start from this state, or null. Shared with the dialog, the History menu and the palette.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        if (status.Branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to revert.";
        }

        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before reverting.";
        }

        return status.HasConflicts ? "Resolve the conflicts before reverting." : null;
    }

    /// <summary>
    /// The toast: "Reverted a1b2c3d · added b2c3d4e", "Revert stopped · 1 file has conflicts", or that the commit's changes
    /// are already undone. <paramref name="added"/> is the new commit, when known.
    /// </summary>
    public static string Message(RebaseResult result, string commit, string current, string? added = null) => result.Outcome switch
    {
        RebaseOutcome.Stopped => "Revert stopped · " + (result.ConflictPaths.Count == 1 ? "1 file has conflicts" : $"{result.ConflictPaths.Count} files have conflicts"),
        RebaseOutcome.Empty or RebaseOutcome.UpToDate => $"Revert of {commit} stopped · {current} no longer has its changes, so there is nothing to undo",
        _ => $"Reverted {commit}" + (added is { Length: >= 7 } ? $" · added {added[..7]}" : string.Empty)
    };

    private static string ShortId(string id) => id.Length > 7 ? id[..7] : id;

    private static string? Check(RevertIntent intent, GitRepositoryStatus status) =>
        Refusal(status) ?? (status.Branch.HeadId is { } head && head != intent.HeadId
            ? $"{RebaseWorkflow.Current(status.Branch)} moved since the commit was read. Nothing was changed; open Revert again."
            : null);
}
