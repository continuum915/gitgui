using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Commit;

public sealed record CommitRequest(Guid SessionId, int Revision, string Summary, string Body)
{
    /// <summary>Replace the last commit (<c>git commit --amend</c>) instead of adding one; the index may be empty (reword).</summary>
    public bool Amend { get; init; }
}

public interface ICommitWorkflow
{
    Task<OperationOutcome> CommitAsync(CommitRequest request, CancellationToken cancellationToken = default);

    /// <summary>The last commit and where it was pushed, for the Amend checkbox; null when there is nothing to amend.</summary>
    Task<GitAmendInfo?> LoadAmendAsync(RepositorySnapshot snapshot, CancellationToken cancellationToken = default);

    /// <summary>The message Git prepared for a merge or squash (MERGE_MSG, else SQUASH_MSG), without comments; null when there is none.</summary>
    Task<string?> LoadMergeMessageAsync(RepositorySnapshot snapshot, CancellationToken cancellationToken = default);
}

public sealed class CommitWorkflow : ICommitWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitCommitService _commits;
    private readonly IGitMergeService _merges;

    public CommitWorkflow(MutationRunner runner, IGitCommitService commits, IGitMergeService merges)
    {
        _runner = runner;
        _commits = commits;
        _merges = merges;
    }

    public Task<string?> LoadMergeMessageAsync(RepositorySnapshot snapshot, CancellationToken cancellationToken = default) =>
        _merges.ReadMergeMessageAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);

    public Task<OperationOutcome> CommitAsync(CommitRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            request.Amend ? "Amend" : "Commit",
            request.SessionId,
            request.Revision,
            (snapshot, token) => CheckAsync(request, snapshot, token),
            (snapshot, token) => WriteAsync(request, snapshot, token));

        return _runner.RunAsync(plan, cancellationToken);
    }

    private async Task<string?> CheckAsync(CommitRequest request, RepositorySnapshot snapshot, CancellationToken token)
    {
        var refusal = CheckState(request, snapshot.Status);
        if (refusal is not null)
        {
            return refusal;
        }

        var identity = await _commits.ReadAuthorIdentityAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
        return identity is null
            ? "Git does not know who you are. Run: git config --global user.name \"Your Name\" and git config --global user.email you@example.com, then commit again. Your message is kept."
            : null;
    }

    private static string? CheckState(CommitRequest request, GitRepositoryStatus status)
    {
        if (string.IsNullOrWhiteSpace(request.Summary))
        {
            return "Enter a commit summary.";
        }

        if (request.Summary.Contains('\n') || request.Summary.Contains('\r'))
        {
            return "The summary must be a single line; put details in the description.";
        }

        // A merge whose conflicts are resolved is finished by committing; Git records
        // both parents from MERGE_HEAD. The result may equal HEAD's tree, so nothing staged is fine.
        if (status.InProgressOperation == GitOperationKind.Merge)
        {
            return MergeRefusal(request, status);
        }

        if (status.InProgressOperation != GitOperationKind.None)
        {
            return $"{status.InProgressOperation.WithArticle()} is in progress. Finish it in a terminal (git status shows the next step), or abort it from the bar above, before committing here.";
        }

        if (status.HasConflicts)
        {
            return "Resolve the conflicts and mark them resolved before committing.";
        }

        if (request.Amend)
        {
            return status.Branch.IsUnborn ? "There is no commit to amend yet." : null;
        }

        return status.Files.Any(file => file.HasStagedChange)
            ? null
            : "Nothing is staged. Stage the files you want to include first.";
    }

    private static string? MergeRefusal(CommitRequest request, GitRepositoryStatus status)
    {
        if (request.Amend)
        {
            return "A merge is in progress. Commit the merge, or abort it from the bar above, before amending.";
        }

        var conflicts = status.Files.Count(file => file.IsUnmerged);
        return conflicts == 0
            ? null
            : $"Resolve the {(conflicts == 1 ? "conflict" : $"{conflicts} conflicts")} and mark {(conflicts == 1 ? "it" : "them")} resolved before committing the merge.";
    }

    public async Task<GitAmendInfo?> LoadAmendAsync(RepositorySnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var session = snapshot.Session;
        var commit = await _commits.ReadLastCommitAsync(session.Root, session.Executable, cancellationToken);
        return commit is null
            ? null
            : new GitAmendInfo(commit, await _commits.ReadRemoteBranchesWithHeadAsync(session.Root, session.Executable, cancellationToken));
    }

    private async Task<string> WriteAsync(CommitRequest request, RepositorySnapshot snapshot, CancellationToken token)
    {
        var session = snapshot.Session;
        var (summary, body) = (request.Summary.Trim(), request.Body.Trim());
        var result = request.Amend
            ? await _commits.AmendAsync(session.Root, summary, body, session.Executable, token)
            : await _commits.CommitAsync(session.Root, summary, body, session.Executable, token);

        var branch = snapshot.Status.Branch;
        var target = branch.IsDetached ? "detached HEAD" : branch.Head;
        var old = branch.HeadId is { } id ? id[..Math.Min(7, id.Length)] : "HEAD";
        if (snapshot.Status.Operation is { Kind: GitOperationKind.Merge } merge)
        {
            return $"Merged {merge.Source ?? "the branch"} into {target} · {result.CommitId}";
        }

        return request.Amend ? $"Amended {old} → {result.CommitId} on {target}" : $"Committed {result.CommitId} to {target}";
    }
}
