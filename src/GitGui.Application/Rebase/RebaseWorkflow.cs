using GitGui.Application.Abstractions;
using GitGui.Application.Merge;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Rebase;

/// <summary>
/// Rebase onto what the dialog previewed: <paramref name="Preview"/> holds the commits it saw, so the rebase runs only
/// if neither HEAD nor the onto branch moved. <paramref name="OntoName"/> is the branch as the user knows it ("origin/main").
/// </summary>
public sealed record RebaseIntent(Guid SessionId, int Revision, RebaseRequest Rebase, RebasePreview Preview, string OntoName);

/// <summary>The outcome, plus what Git did when it ran (null when it was refused before running).</summary>
public sealed record RebaseRun(OperationOutcome Outcome, RebaseResult? Result);

/// <summary>A preview, or why there is none. A read: it never takes the operation lock.</summary>
public sealed record RebasePreviewResult(RebasePreview? Preview, string? Problem = null, string? Details = null);

public interface IRebaseWorkflow
{
    /// <summary>Local and remote-tracking branches other than the current one. A read.</summary>
    Task<MergeSourcesResult> SourcesAsync(CancellationToken cancellationToken = default);

    Task<RebasePreviewResult> PreviewAsync(string ontoRef, CancellationToken cancellationToken = default);

    Task<RebaseRun> RebaseAsync(RebaseIntent intent, CancellationToken cancellationToken = default);
}

public sealed class RebaseWorkflow : IRebaseWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitRebaseService _rebases;
    private readonly IGitBranchService _branches;

    public RebaseWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitRebaseService rebases, IGitBranchService branches)
    {
        _runner = runner;
        _sessions = sessions;
        _rebases = rebases;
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

    public async Task<RebasePreviewResult> PreviewAsync(string ontoRef, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new RebasePreviewResult(null, "Open a repository first.");
        }

        try
        {
            var session = snapshot.Session;
            return new RebasePreviewResult(await _rebases.PreviewAsync(session.Root, ontoRef, session.Executable, cancellationToken));
        }
        catch (GitCommandException exception)
        {
            return new RebasePreviewResult(null, exception.Message, exception.Details);
        }
    }

    public async Task<RebaseRun> RebaseAsync(RebaseIntent intent, CancellationToken cancellationToken = default)
    {
        RebaseResult? result = null;
        var plan = new MutationPlan(
            "Rebase",
            intent.SessionId,
            intent.Revision,
            (snapshot, token) => CheckAsync(intent, snapshot, token),
            async (snapshot, token) =>
            {
                result = await _rebases.RebaseAsync(snapshot.Session.Root, intent.Rebase, snapshot.Session.Executable, token);
                return RebaseMessages.Message(result, Current(snapshot.Status.Branch), intent.OntoName, intent.Preview.FastForwardCount);
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return new RebaseRun(result is null ? outcome : outcome.WithWarnings(RebaseMessages.Warnings(result)), result);
    }

    /// <summary>Why a rebase cannot start from this state, or null. Shared with the Rebase button's hint.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        if (status.Branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to rebase.";
        }

        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before rebasing.";
        }

        return status.HasConflicts ? "Resolve the conflicts before rebasing." : null;
    }

    /// <summary>The branch being rebased, as the user knows it ("feature", or "detached HEAD (a1b2c3d)").</summary>
    public static string Current(GitRepositoryBranchStatus branch) => branch.IsDetached
        ? branch.HeadId is { Length: >= 7 } id ? $"detached HEAD ({id[..7]})" : "detached HEAD"
        : branch.Head;

    private async Task<string?> CheckAsync(RebaseIntent intent, RepositorySnapshot snapshot, CancellationToken token)
    {
        if (Refusal(snapshot.Status) is { } refusal)
        {
            return refusal;
        }

        var session = snapshot.Session;
        var now = await _rebases.ReadCommitsAsync(session.Root, intent.Rebase.OntoRef, session.Executable, token);
        return now == intent.Preview.Heads
            ? null
            : $"{Current(snapshot.Status.Branch)} or {intent.OntoName} moved since the rebase was previewed. Nothing was changed; open Rebase again to see the new preview.";
    }
}
