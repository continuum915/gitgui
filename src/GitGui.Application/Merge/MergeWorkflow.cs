using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Merge;

/// <summary>
/// Merge what the dialog previewed: <paramref name="Preview"/> holds the commits it saw, so the merge runs only if
/// neither HEAD nor the source moved. <paramref name="SourceName"/> is the branch as the user knows it ("origin/main").
/// </summary>
public sealed record MergeIntent(Guid SessionId, int Revision, MergeRequest Merge, MergePreview Preview, string SourceName);

/// <summary>The outcome, plus what Git did when it ran (null when it was refused before running).</summary>
public sealed record MergeRun(OperationOutcome Outcome, MergeResult? Result);

/// <summary>A preview, or why there is none. A read: it never takes the operation lock.</summary>
public sealed record MergePreviewResult(MergePreview? Preview, string? Problem = null, string? Details = null);

/// <summary>What the installed Git supports, for the dialog's options.</summary>
public sealed record MergeSupport(bool CanPreviewConflicts, bool CanAutostash);

/// <summary>The branches that can be merged, or why they could not be read.</summary>
public sealed record MergeSourcesResult(IReadOnlyList<GitBranch> Branches, string? Problem = null);

public interface IMergeWorkflow
{
    MergeSupport Support { get; }

    /// <summary>Local and remote-tracking branches other than the current one. A read.</summary>
    Task<MergeSourcesResult> SourcesAsync(CancellationToken cancellationToken = default);

    Task<MergePreviewResult> PreviewAsync(string sourceRef, CancellationToken cancellationToken = default);

    Task<MergeRun> MergeAsync(MergeIntent intent, CancellationToken cancellationToken = default);
}

public sealed class MergeWorkflow : IMergeWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitMergeService _merges;
    private readonly IGitBranchService _branches;

    public MergeWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitMergeService merges, IGitBranchService branches)
    {
        _runner = runner;
        _sessions = sessions;
        _merges = merges;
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

    public MergeSupport Support => _sessions.Current?.Session.Executable.Version is { } version
        ? new MergeSupport(GitMergeSupport.CanPreviewConflicts(version), GitMergeSupport.CanAutostash(version))
        : new MergeSupport(true, true);

    public async Task<MergePreviewResult> PreviewAsync(string sourceRef, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new MergePreviewResult(null, "Open a repository first.");
        }

        try
        {
            var session = snapshot.Session;
            return new MergePreviewResult(await _merges.PreviewAsync(session.Root, sourceRef, session.Executable, cancellationToken));
        }
        catch (GitCommandException exception)
        {
            return new MergePreviewResult(null, exception.Message, exception.Details);
        }
    }

    public async Task<MergeRun> MergeAsync(MergeIntent intent, CancellationToken cancellationToken = default)
    {
        MergeResult? result = null;
        var plan = new MutationPlan(
            "Merge",
            intent.SessionId,
            intent.Revision,
            (snapshot, token) => CheckAsync(intent, snapshot, token),
            async (snapshot, token) =>
            {
                result = await _merges.MergeAsync(snapshot.Session.Root, intent.Merge, snapshot.Session.Executable, token);
                return MergeMessages.Message(result, intent, Current(snapshot.Status.Branch));
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return new MergeRun(result is null ? outcome : outcome.WithWarnings(MergeMessages.Warnings(result)), result);
    }

    /// <summary>Why a merge cannot start from this state, or null. Shared with the Merge button's hint.</summary>
    public static string? Refusal(GitRepositoryStatus status)
    {
        if (status.Branch.IsUnborn)
        {
            return "This branch has no commits yet, so there is nothing to merge into.";
        }

        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before merging.";
        }

        return status.HasConflicts ? "Resolve the conflicts before merging." : null;
    }

    /// <summary>The branch being merged into, as the user knows it.</summary>
    public static string Current(GitRepositoryBranchStatus branch) => branch.IsDetached ? "detached HEAD" : branch.Head;

    private async Task<string?> CheckAsync(MergeIntent intent, RepositorySnapshot snapshot, CancellationToken token)
    {
        if (Refusal(snapshot.Status) is { } refusal)
        {
            return refusal;
        }

        var session = snapshot.Session;
        var now = await _merges.ReadCommitsAsync(session.Root, intent.Merge.SourceRef, session.Executable, token);
        return now == intent.Preview.Commits
            ? null
            : $"{Current(snapshot.Status.Branch)} or {intent.SourceName} moved since the merge was previewed. Nothing was changed; open Merge again to see the new preview.";
    }
}
