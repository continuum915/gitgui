using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>Scripted cherry-pick, revert and reset reads and results. Its own class, like <see cref="FakeRebase"/>.</summary>
internal sealed class FakeCommitActions : IGitCommitActionService
{
    public const string Head = "3f2a91c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";

    /// <summary>Candidates by branch ref; a ref without any lists <see cref="Make"/>'s four commits.</summary>
    public Dictionary<string, CherryPickPreview> Candidates { get; } = new();

    public List<string> CandidateCalls { get; } = new();

    /// <summary>The ticked ids of each conflict preview read.</summary>
    public List<IReadOnlyList<string>> PreviewCalls { get; } = new();

    /// <summary>Where the simulated pick stops, by the ticked ids; null means no conflicts.</summary>
    public Func<CherryPickPreview, IReadOnlyList<string>, RebaseStop?>? StopsAt { get; set; }

    public Exception? CandidatesFailure { get; set; }

    public List<CherryPickRequest> CherryPickCalls { get; } = new();

    public RebaseResult Result { get; set; } = new(RebaseOutcome.Replayed, 2, 2, []) { Added = 2 };

    public Exception? CherryPickFailure { get; set; }

    /// <summary>Runs after a pick, e.g. to change the fake status the refresh will read.</summary>
    public Action<CherryPickRequest>? Picked { get; set; }

    /// <summary>Newest first: an ordinary commit, one already applied, a merge and another ordinary commit.</summary>
    public static CherryPickPreview Make(bool leftover = false, int more = 0) => new(
        [
            Candidate("c2d95f3e", "Show the audit trail in the report", "Mira Chen"),
            Candidate("8b41e07a", "Record who changed each account", "Mira Chen") with { AlreadyApplied = true },
            Candidate("5e6f7a8b", "Merge branch 'audit-ui' into spike/audit-trail", "Jon Park", merge: true),
            Candidate("3f9a2c1d", "Add the audit table", "Jon Park"),
        ],
        Head,
        leftover,
        null,
        null)
    {
        More = more
    };

    public static CherryPickCandidate Candidate(string prefix, string subject, string author, bool merge = false) =>
        new(new GitCommitSummary(prefix + new string('0', 40 - prefix.Length), subject, author, DateTimeOffset.Now.AddDays(-2),
            merge ? ["p1" + new string('0', 38), "p2" + new string('0', 38)] : ["p1" + new string('0', 38)]), false, merge);

    public Task<CherryPickPreview> CandidatesAsync(string repositoryPath, string branchRef, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        CandidateCalls.Add(branchRef);
        return CandidatesFailure is not null
            ? Task.FromException<CherryPickPreview>(CandidatesFailure)
            : Task.FromResult(Candidates.TryGetValue(branchRef, out var preview) ? preview : Make());
    }

    public Task<CherryPickPreview> PreviewPickAsync(string repositoryPath, CherryPickPreview candidates, IReadOnlyList<string> commitIds, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        PreviewCalls.Add(commitIds);
        return Task.FromResult(candidates with { StopsAt = StopsAt?.Invoke(candidates, commitIds) });
    }

    public Task<RebaseResult> CherryPickAsync(string repositoryPath, CherryPickRequest request, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        CherryPickCalls.Add(request);
        if (CherryPickFailure is not null)
        {
            return Task.FromException<RebaseResult>(CherryPickFailure);
        }

        Picked?.Invoke(request);
        return Task.FromResult(Result);
    }

    /// <summary>The revert preview by commit id; null reads an ordinary commit with no conflicts.</summary>
    public Func<string, RevertPreview>? RevertPreview { get; set; }

    public List<RevertRequest> RevertCalls { get; } = new();

    public RebaseResult RevertResult { get; set; } = new(RebaseOutcome.Replayed, 1, 1, []) { Added = 1 };

    /// <summary>Runs after a revert, e.g. to move the fake HEAD the refresh will read.</summary>
    public Action<RevertRequest>? Reverted { get; set; }

    /// <summary>The reset preview by target id; null reads one commit leaving and nothing else.</summary>
    public Func<string, ResetPreview>? ResetPreview { get; set; }

    public List<ResetRequest> ResetCalls { get; } = new();

    /// <summary>What a reset returns; null returns HEAD as the old head and no backup.</summary>
    public ResetResult? ResetResult { get; set; }

    /// <summary>Runs after a reset or an Undo (with the request and where HEAD goes), e.g. to move the fake HEAD.</summary>
    public Action<ResetRequest, string>? Moved { get; set; }

    public List<(ResetRequest Request, ResetResult Result)> UndoCalls { get; } = new();

    public Exception? UndoFailure { get; set; }

    public Task<RevertPreview> PreviewRevertAsync(string repositoryPath, string commitId, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(RevertPreview?.Invoke(commitId) ?? new RevertPreview(new RebaseCommit(commitId, "Reverted subject"), Head, false, false));

    public Task<RebaseResult> RevertAsync(string repositoryPath, RevertRequest request, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RevertCalls.Add(request);
        Reverted?.Invoke(request);
        return Task.FromResult(RevertResult);
    }

    public Task<ResetPreview> ResetPreviewAsync(string repositoryPath, string targetId, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(ResetPreview?.Invoke(targetId) ?? new ResetPreview(Head, targetId, [new RebaseCommit(Head, "Leaving subject")]) { LeavingCount = 1 });

    public Task<ResetResult> ResetAsync(string repositoryPath, ResetRequest request, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ResetCalls.Add(request);
        Moved?.Invoke(request, request.TargetId);
        return Task.FromResult(ResetResult ?? new ResetResult(Head, null) { Branch = "refs/heads/main" });
    }

    public Task UndoResetAsync(string repositoryPath, ResetRequest request, ResetResult result, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        UndoCalls.Add((request, result));
        if (UndoFailure is not null)
        {
            return Task.FromException(UndoFailure);
        }

        Moved?.Invoke(request, result.OldHeadId);
        return Task.CompletedTask;
    }
}
