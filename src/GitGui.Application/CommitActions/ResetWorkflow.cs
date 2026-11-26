using GitGui.Application.Abstractions;
using GitGui.Application.Merge;
using GitGui.Application.Operations;
using GitGui.Application.Rebase;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.CommitActions;

/// <summary>
/// Reset what the dialog showed: <paramref name="Preview"/> is the read the user reviewed (HEAD, what leaves), so the run
/// refuses if HEAD moved. <paramref name="TargetName"/> names the target in the toast ("a1b2c3d", "origin/main").
/// </summary>
public sealed record ResetIntent(Guid SessionId, int Revision, ResetRequest Reset, ResetPreview Preview, string TargetName);

/// <summary>A finished (or refused) reset; <see cref="Result"/> is what Undo needs, null when nothing ran.</summary>
public sealed record ResetRun(OperationOutcome Outcome, ResetResult? Result);

/// <summary>The reset preview, or why there is none. A read.</summary>
public sealed record ResetRead(ResetPreview? Preview, string? Problem = null, string? Details = null);

/// <summary>Undo a soft or mixed reset: what was asked and what it did.</summary>
public sealed record ResetUndo(Guid SessionId, int Revision, ResetRequest Reset, ResetResult Result);

public interface IResetWorkflow
{
    /// <summary>What resetting HEAD to <paramref name="targetId"/> would do. A read: no lock.</summary>
    Task<ResetRead> PreviewAsync(string targetId, CancellationToken cancellationToken = default);

    /// <summary>The commit the current branch's upstream points at, or null when it has none (or it can't be read). A read.</summary>
    Task<string?> UpstreamTipAsync(CancellationToken cancellationToken = default);

    Task<ResetRun> ResetAsync(ResetIntent intent, CancellationToken cancellationToken = default);

    Task<OperationOutcome> UndoAsync(ResetUndo undo, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reset the current branch (or detached HEAD) to a commit, soft / mixed / hard: the dialog's
/// read without the lock, the run (with the hard reset's backup stash in the same write) refusing when HEAD moved, and Undo.
/// </summary>
public sealed class ResetWorkflow : IResetWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitCommitActionService _actions;
    private readonly IGitBranchService _branches;

    public ResetWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitCommitActionService actions, IGitBranchService branches)
    {
        _runner = runner;
        _sessions = sessions;
        _actions = actions;
        _branches = branches;
    }

    public async Task<ResetRead> PreviewAsync(string targetId, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new ResetRead(null, "Open a repository first.");
        }

        try
        {
            return new ResetRead(await _actions.ResetPreviewAsync(snapshot.Session.Root, targetId, snapshot.Session.Executable, cancellationToken));
        }
        catch (GitCommandException exception)
        {
            return new ResetRead(null, exception.Message, exception.Details);
        }
    }

    public async Task<string?> UpstreamTipAsync(CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { Status.Branch: { HasUpstream: true, IsDetached: false } branch } snapshot)
        {
            return null;
        }

        try
        {
            var all = await _branches.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);
            return all.FirstOrDefault(found => found.IsRemote && found.Name == branch.Upstream)?.TipId;
        }
        catch (GitCommandException)
        {
            return null;
        }
    }

    public async Task<ResetRun> ResetAsync(ResetIntent intent, CancellationToken cancellationToken = default)
    {
        ResetResult? result = null;
        var plan = new MutationPlan(
            "Reset",
            intent.SessionId,
            intent.Revision,
            (snapshot, _) => Task.FromResult(Check(intent, snapshot.Status)),
            async (snapshot, token) =>
            {
                result = await _actions.ResetAsync(snapshot.Session.Root, intent.Reset, snapshot.Session.Executable, token);
                return Message(intent, result, snapshot.Status.Branch);
            });

        return new ResetRun(await _runner.RunAsync(plan, cancellationToken), result);
    }

    public Task<OperationOutcome> UndoAsync(ResetUndo undo, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            "Undo reset",
            undo.SessionId,
            undo.Revision,
            (snapshot, _) => Task.FromResult(Refusal(snapshot.Status)),
            async (snapshot, token) =>
            {
                await _actions.UndoResetAsync(snapshot.Session.Root, undo.Reset, undo.Result, snapshot.Session.Executable, token);
                return $"Undid the reset · {RebaseWorkflow.Current(snapshot.Status.Branch)} is back at {Short(undo.Result.OldHeadId)}";
            });
        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>Why a reset cannot start from this state, or null. Shared with the dialog, the History menu and the palette.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        if (status.Branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to reset.";
        }

        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before resetting.";
        }

        return status.HasConflicts ? "Resolve the conflicts before resetting." : null;
    }

    /// <summary>Why HEAD can't be reset to <paramref name="targetId"/>: the shared refusals, or "This is where main already is".</summary>
    public static string? Refusal(GitRepositoryStatus status, string targetId) =>
        Refusal(status) ?? (status.Branch.HeadId == targetId ? $"This is where {Name(status.Branch)} already is" : null);

    /// <summary>
    /// The toast: "Reset main to a1b2c3d · 3 commits left the branch" (or "· moved forward 2 commits"), plus " · your
    /// changes are in stash@{0}" after a hard reset with a backup (a hard reset also says "it was at 3f2a91c").
    /// </summary>
    public static string Message(ResetIntent intent, ResetResult result, GitRepositoryBranchStatus branch)
    {
        var preview = intent.Preview;
        var parts = new List<string> { branch.IsDetached ? $"Moved detached HEAD to {intent.TargetName}" : $"Reset {branch.Head} to {intent.TargetName}" };
        if (preview.LeavingCount > 0)
        {
            parts.Add(preview.LeavingCount == 1 ? "1 commit left the branch" : $"{preview.LeavingCount} commits left the branch");
        }

        if (preview.Forward > 0)
        {
            parts.Add($"moved forward {MergeMessages.Count(preview.Forward, "commit")}");
        }

        // A hard reset has no Undo: name where it was and the backup instead.
        if (intent.Reset.Mode == ResetMode.Hard)
        {
            parts.Add($"it was at {Short(result.OldHeadId)}");
        }

        if (result.Backup is { } stash)
        {
            parts.Add($"your changes are in {stash}");
        }

        return string.Join(" · ", parts);
    }

    private static string Name(GitRepositoryBranchStatus branch) => branch.IsDetached ? "HEAD" : branch.Head;

    private static string Short(string id) => id.Length > 7 ? id[..7] : id;

    private static string? Check(ResetIntent intent, GitRepositoryStatus status) =>
        Refusal(status, intent.Reset.TargetId) ?? (status.Branch.HeadId is { } head && head != intent.Preview.HeadId
            ? $"{RebaseWorkflow.Current(status.Branch)} moved since the reset was previewed. Nothing was changed; open Reset again."
            : null);
}
