using GitGui.Application.Abstractions;
using GitGui.Application.Merge;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Rebase;

/// <summary>A read for the plan editor, or why there is none. Reads never take the operation lock.</summary>
public sealed record RebasePlanRead<T>(T? Value, string? Problem = null, string? Details = null);

/// <summary>Run <paramref name="Plan"/> as the editor read it; <paramref name="Branch"/> is the branch rewritten ("feature").</summary>
public sealed record RebasePlanIntent(Guid SessionId, int Revision, RebasePlan Plan, bool AutoStash, string Branch)
{
    /// <summary>What the plan does, for the result toast.</summary>
    public RebasePlanCounts Counts => RebasePlanRules.Count(Plan);
}

public interface IInteractiveRebaseWorkflow
{
    /// <summary>The commits after <paramref name="startId"/> (the default start when null) and the other possible starts.</summary>
    Task<RebasePlanRead<RebaseRange>> RangeAsync(string? startId, CancellationToken cancellationToken = default);

    Task<RebasePlanRead<RebasePlanPreview>> PreviewAsync(RebasePlan plan, CancellationToken cancellationToken = default);

    /// <summary>The files a commit changed, for telling the plan's rows apart.</summary>
    Task<RebasePlanRead<IReadOnlyList<GitCommitFile>>> FilesAsync(string commitId, CancellationToken cancellationToken = default);

    Task<RebaseRun> RunAsync(RebasePlanIntent intent, CancellationToken cancellationToken = default);
}

/// <summary>
/// Interactive rebase: reads for the plan editor, and the run as a mutation whose stale check
/// refuses when HEAD moved since the plan was read.
/// </summary>
public sealed class InteractiveRebaseWorkflow : IInteractiveRebaseWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitInteractiveRebaseService _rebases;
    private readonly IGitHistoryService _history;

    public InteractiveRebaseWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitInteractiveRebaseService rebases, IGitHistoryService history)
    {
        _runner = runner;
        _sessions = sessions;
        _rebases = rebases;
        _history = history;
    }

    public Task<RebasePlanRead<RebaseRange>> RangeAsync(string? startId, CancellationToken cancellationToken = default) =>
        ReadAsync((session, token) => _rebases.RangeAsync(session.Root, startId, session.Executable, token), cancellationToken);

    public Task<RebasePlanRead<RebasePlanPreview>> PreviewAsync(RebasePlan plan, CancellationToken cancellationToken = default) =>
        ReadAsync((session, token) => _rebases.PreviewAsync(session.Root, plan, session.Executable, token), cancellationToken);

    public Task<RebasePlanRead<IReadOnlyList<GitCommitFile>>> FilesAsync(string commitId, CancellationToken cancellationToken = default) =>
        ReadAsync<IReadOnlyList<GitCommitFile>>(
            async (session, token) => (await _history.GetDetailsAsync(session.Root, commitId, session.Executable, token)).Files,
            cancellationToken);

    public async Task<RebaseRun> RunAsync(RebasePlanIntent intent, CancellationToken cancellationToken = default)
    {
        RebaseResult? result = null;
        var plan = new MutationPlan(
            "Edit commits",
            intent.SessionId,
            intent.Revision,
            (snapshot, _) => Task.FromResult(Check(intent, snapshot.Status)),
            async (snapshot, token) =>
            {
                result = await _rebases.RunAsync(snapshot.Session.Root, intent.Plan, intent.AutoStash, snapshot.Session.Executable, token);
                return Message(result, intent);
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return new RebaseRun(result is null ? outcome : outcome.WithWarnings(RebaseMessages.Warnings(result)), result);
    }

    /// <summary>Why commits cannot be edited from this state, or null. Shared with the "Edit branch commits…" hint.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        if (status.Branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to edit.";
        }

        if (status.Branch.IsDetached)
        {
            return "HEAD is detached. Switch to a branch to edit its commits.";
        }

        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before editing commits.";
        }

        return status.HasConflicts ? "Resolve the conflicts before editing commits." : null;
    }

    /// <summary>"Rewrote feature · 7 commits → 5", or the stop it reached.</summary>
    public static string Message(RebaseResult result, RebasePlanIntent intent) => result.Outcome switch
    {
        RebaseOutcome.Replayed or RebaseOutcome.UpToDate =>
            $"Rewrote {intent.Branch} · {MergeMessages.Count(intent.Counts.Before, "commit")} → {intent.Counts.After}",
        _ => RebaseMessages.Stopped(result, GitOperationKind.Rebase)
    };

    private static string? Check(RebasePlanIntent intent, GitRepositoryStatus status) =>
        Refusal(status) ?? (status.Branch.HeadId is { } head && head != intent.Plan.HeadId
            ? $"{intent.Branch} moved since the plan was read. Nothing was changed; reload the plan."
            : null);

    private async Task<RebasePlanRead<T>> ReadAsync<T>(Func<RepositorySession, CancellationToken, Task<T>> read, CancellationToken token)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new RebasePlanRead<T>(default, "Open a repository first.");
        }

        try
        {
            return new RebasePlanRead<T>(await read(snapshot.Session, token));
        }
        catch (GitCommandException exception)
        {
            return new RebasePlanRead<T>(default, exception.Message, exception.Details);
        }
    }
}
