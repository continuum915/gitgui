using GitGui.Application.Abstractions;
using GitGui.Application.Merge;
using GitGui.Application.Operations;
using GitGui.Application.Rebase;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.CommitActions;

/// <summary>
/// Cherry-pick what the dialog showed: <paramref name="HeadId"/> is where HEAD was when the candidates were read, so the
/// run refuses if it moved. <paramref name="SourceName"/> is the branch as the user knows it ("feature", "origin/main").
/// </summary>
public sealed record CherryPickIntent(Guid SessionId, int Revision, CherryPickRequest Pick, string HeadId, string SourceName);

/// <summary>A candidate list or simulated pick, or why there is none. A read: it never takes the operation lock.</summary>
public sealed record CherryPickRead(CherryPickPreview? Preview, string? Problem = null, string? Details = null);

public interface ICherryPickWorkflow
{
    /// <summary>Local and remote-tracking branches other than the current one. A read.</summary>
    Task<MergeSourcesResult> SourcesAsync(CancellationToken cancellationToken = default);

    /// <summary>The commits of <paramref name="branchRef"/> that HEAD does not have, newest first. A read.</summary>
    Task<CherryPickRead> CandidatesAsync(string branchRef, CancellationToken cancellationToken = default);

    /// <summary><paramref name="candidates"/> with the simulated pick of <paramref name="commitIds"/> (oldest first). A read.</summary>
    Task<CherryPickRead> PreviewAsync(CherryPickPreview candidates, IReadOnlyList<string> commitIds, CancellationToken cancellationToken = default);

    Task<RebaseRun> CherryPickAsync(CherryPickIntent intent, CancellationToken cancellationToken = default);
}

/// <summary>
/// Cherry-pick commits from another branch onto HEAD: the dialog's reads without the
/// lock, and the run as a mutation whose stale check refuses when HEAD moved since the candidates were read.
/// </summary>
public sealed class CherryPickWorkflow : ICherryPickWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitCommitActionService _actions;
    private readonly IGitBranchService _branches;

    public CherryPickWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitCommitActionService actions, IGitBranchService branches)
    {
        _runner = runner;
        _sessions = sessions;
        _actions = actions;
        _branches = branches;
    }

    public async Task<MergeSourcesResult> SourcesAsync(CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new MergeSourcesResult([], "Open a repository first.");
        }

        try
        {
            var all = await _branches.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);
            return new MergeSourcesResult(all.Where(branch => !branch.IsCurrent).ToList());
        }
        catch (GitCommandException exception)
        {
            return new MergeSourcesResult([], exception.Message);
        }
    }

    public Task<CherryPickRead> CandidatesAsync(string branchRef, CancellationToken cancellationToken = default) =>
        ReadAsync(session => _actions.CandidatesAsync(session.Root, branchRef, session.Executable, cancellationToken));

    public Task<CherryPickRead> PreviewAsync(CherryPickPreview candidates, IReadOnlyList<string> commitIds, CancellationToken cancellationToken = default) =>
        ReadAsync(session => _actions.PreviewPickAsync(session.Root, candidates, commitIds, session.Executable, cancellationToken));

    public async Task<RebaseRun> CherryPickAsync(CherryPickIntent intent, CancellationToken cancellationToken = default)
    {
        RebaseResult? result = null;
        var plan = new MutationPlan(
            "Cherry-pick",
            intent.SessionId,
            intent.Revision,
            (snapshot, _) => Task.FromResult(Check(intent, snapshot.Status)),
            async (snapshot, token) =>
            {
                result = await _actions.CherryPickAsync(snapshot.Session.Root, intent.Pick, snapshot.Session.Executable, token);
                return Message(result, RebaseWorkflow.Current(snapshot.Status.Branch), intent.Pick.CommitIds.Count);
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return new RebaseRun(result is null ? outcome : outcome.WithWarnings(RebaseMessages.Warnings(result)), result);
    }

    /// <summary>Why a cherry-pick cannot start from this state, or null. Shared with the dialog and the sidebar's hint.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        if (status.Branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to cherry-pick onto.";
        }

        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before cherry-picking.";
        }

        return status.HasConflicts ? "Resolve the conflicts before cherry-picking." : null;
    }

    /// <summary>
    /// The toast: "Cherry-picked 3 commits onto main" (+ " · 1 was already there and was dropped"), "Stopped at commit 2 of 3 ·
    /// 2 files have conflicts", or why nothing was added. <paramref name="picked"/> is how many commits were ticked.
    /// </summary>
    public static string Message(RebaseResult result, string current, int picked)
    {
        var added = result.Added > 0 ? Math.Min(result.Added, picked) : picked;
        return result.Outcome switch
        {
            RebaseOutcome.Stopped => RebaseMessages.Stopped(result, GitOperationKind.CherryPick),
            RebaseOutcome.Empty => $"Stopped at commit {result.Step} of {result.Total} · it has no changes left to add to {current}",
            RebaseOutcome.UpToDate => picked == 1
                ? $"Nothing was cherry-picked: the commit is already in {current}"
                : $"Nothing was cherry-picked: all {picked} commits are already in {current}",
            _ => $"Cherry-picked {MergeMessages.Count(added, "commit")} onto {current}" + Dropped(picked - added)
        };
    }

    private static string Dropped(int count) => count switch
    {
        <= 0 => string.Empty,
        1 => " · 1 was already there and was dropped",
        _ => $" · {count} were already there and were dropped"
    };

    private static string? Check(CherryPickIntent intent, GitRepositoryStatus status) =>
        Refusal(status) ?? (status.Branch.HeadId is { } head && head != intent.HeadId
            ? $"{RebaseWorkflow.Current(status.Branch)} moved since the commits were read. Nothing was changed; open Cherry-pick again."
            : null);

    private async Task<CherryPickRead> ReadAsync(Func<RepositorySession, Task<CherryPickPreview>> read)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new CherryPickRead(null, "Open a repository first.");
        }

        try
        {
            return new CherryPickRead(await read(snapshot.Session));
        }
        catch (GitCommandException exception)
        {
            return new CherryPickRead(null, exception.Message, exception.Details);
        }
    }
}
