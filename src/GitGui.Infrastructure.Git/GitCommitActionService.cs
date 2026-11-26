using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Cherry-pick, revert and reset on HEAD: the candidate list, the simulated pick or revert, the reset preview, and the runs.
/// Runs never open an editor; results come from <see cref="SequenceOutcomeReader"/>.
/// </summary>
public sealed class GitCommitActionService : IGitCommitActionService
{
    private static readonly GitCommandResult NoResult = new(1, string.Empty, string.Empty);
    private readonly IGitProcessRunner _processRunner;
    private readonly GitOperationDetector _detector;
    private readonly GitDiscardService _backups;

    public GitCommitActionService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
        _detector = new GitOperationDetector(processRunner);
        _backups = new GitDiscardService(processRunner);
    }

    public async Task<CherryPickPreview> CandidatesAsync(
        string repositoryPath,
        string branchRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var git = Git(repositoryPath, executable, cancellationToken);
        var head = await HeadAsync(git, "cherry-pick onto");
        if (branchRef.Length == 0 || branchRef.StartsWith('-'))
        {
            throw new ArgumentException("The branch must be a ref name such as refs/heads/feature.", nameof(branchRef));
        }

        var branch = await git.CommitIdAsync(branchRef)
            ?? throw new GitCommandException($"{branchRef} no longer names a commit. Refresh and choose again.", NoResult, isRefusal: true);
        var range = $"{head}...{branch}";
        var listed = await git.RunAsync(
            ["log", "-z", "--no-color", "--decorate=full", "--topo-order", "--cherry-mark", "--right-only",
             $"--max-count={CommitActionSupport.CandidateLimit}", $"--format=%m{HistoryParser.Field}{HistoryParser.SummaryFormat}", range, "--"]);
        listed.EnsureSuccess("Git could not list the commits to cherry-pick.");
        var candidates = CommitActionText.ParseCandidates(listed.StandardOutput);
        var total = await git.CountAsync("--right-only", range);
        return new CherryPickPreview(candidates, head, await HasLeftoverAsync(repositoryPath, executable, cancellationToken), null, null)
        {
            More = Math.Max(0, total - candidates.Count)
        };
    }

    public async Task<CherryPickPreview> PreviewPickAsync(
        string repositoryPath,
        CherryPickPreview candidates,
        IReadOnlyList<string> commitIds,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var picked = CommitActionText.OldestFirst(candidates, commitIds);
        if (picked.Count == 0)
        {
            return candidates with { StopsAt = null, UnknownReason = null };
        }

        var (stop, unknown) = await RebasePreviewReader.ReplayAsync(Git(repositoryPath, executable, cancellationToken), candidates.HeadId, picked);
        return candidates with { StopsAt = stop, UnknownReason = unknown };
    }

    public async Task<RevertPreview> PreviewRevertAsync(
        string repositoryPath,
        string commitId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var git = Git(repositoryPath, executable, cancellationToken);
        var head = await HeadAsync(git, "revert");
        var (commit, parents) = await ReadCommitAsync(git, commitId);
        var preview = new RevertPreview(commit, head, parents.Length > 1, await HasLeftoverAsync(repositoryPath, executable, cancellationToken))
        {
            MergedName = parents.Length > 1 ? OperationFiles.MergeSource(commit.Subject) ?? OperationFiles.ShortId(parents[1]) : null
        };
        if (RebasePreviewReader.CannotPreview(git, 1) is { } reason)
        {
            return preview with { UnknownReason = reason };
        }

        // Reverting c is merging c's parent into HEAD with c as the base; for a merge, its first parent (-m 1).
        var (tree, paths) = await RebasePreviewReader.MergeStepAsync(git, commit.Id, head, commit.Id + "^");
        return paths is not null ? preview with { StopsAt = new RebaseStop(1, commit, paths) }
            : tree is null ? preview with { UnknownReason = "No conflict preview: Git could not simulate the revert" }
            : preview;
    }

    public async Task<RebaseResult> CherryPickAsync(
        string repositoryPath,
        CherryPickRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var git = Git(repositoryPath, executable, cancellationToken);
        var head = await HeadAsync(git, "cherry-pick onto");
        var ids = request.CommitIds.Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0 || !ids.All(CommitActionCommand.IsCommitId))
        {
            throw new ArgumentException("Cherry-pick takes one or more full commit ids.", nameof(request));
        }

        // Newest first among the commits HEAD lacks; a requested id missing here is already in HEAD.
        var order = await git.RunAsync(["rev-list", "--topo-order", .. ids, "^" + head, "--"]);
        order.EnsureSuccess("Git could not order the commits to cherry-pick.");
        var newestFirst = order.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (ids.FirstOrDefault(id => !newestFirst.Contains(id, StringComparer.Ordinal)) is { } inHead)
        {
            throw new GitCommandException($"{OperationFiles.ShortId(inHead)} is already in HEAD. Nothing was changed; open the dialog again.", NoResult, isRefusal: true);
        }

        await ClearLeftoverAsync(git, request.ClearLeftover, repositoryPath, executable, cancellationToken);
        var arguments = CommitActionCommand.CherryPick(request, newestFirst, CommitActionSupport.CanDropEmpty(executable.Version));
        var before = new SequenceOutcomeReader.Before(GitOperationKind.CherryPick, head, null, ids.Count);
        return await SequenceOutcomeReader.ClassifyAsync(git, before, await git.RunWithoutEditorAsync(arguments), "cherry-pick");
    }

    public async Task<RebaseResult> RevertAsync(
        string repositoryPath,
        RevertRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var git = Git(repositoryPath, executable, cancellationToken);
        var head = await HeadAsync(git, "revert");
        var arguments = CommitActionCommand.Revert(request);
        await ClearLeftoverAsync(git, request.ClearLeftover, repositoryPath, executable, cancellationToken);
        var before = new SequenceOutcomeReader.Before(GitOperationKind.Revert, head, null, 1);
        return await SequenceOutcomeReader.ClassifyAsync(git, before, await git.RunWithoutEditorAsync(arguments), "revert");
    }

    public Task<ResetPreview> ResetPreviewAsync(
        string repositoryPath,
        string targetId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        ResetPreviewReader.ReadAsync(Git(repositoryPath, executable, cancellationToken), targetId);

    public Task<ResetResult> ResetAsync(
        string repositoryPath,
        ResetRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        ResetRunner.RunAsync(Git(repositoryPath, executable, cancellationToken), _backups, repositoryPath, request, cancellationToken);

    public Task UndoResetAsync(
        string repositoryPath,
        ResetRequest request,
        ResetResult result,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        ResetRunner.UndoAsync(Git(repositoryPath, executable, cancellationToken), request, result);

    private RebaseGit Git(string root, GitExecutableInfo executable, CancellationToken token) => new(_processRunner, root, executable, token);

    private async Task<bool> HasLeftoverAsync(string root, GitExecutableInfo executable, CancellationToken token) =>
        (await _detector.DescribeAsync(root, executable, token)).HasLeftoverList;

    /// <summary>
    /// A list left behind by an earlier sequence makes a later multi-commit pick fail and a later Continue resume the old
    /// list (probed), so it is cleared with <c>cherry-pick --quit</c> when the request says the user saw it; otherwise refused.
    /// </summary>
    private async Task ClearLeftoverAsync(RebaseGit git, bool clear, string root, GitExecutableInfo executable, CancellationToken token)
    {
        if (!await HasLeftoverAsync(root, executable, token))
        {
            return;
        }

        if (!clear)
        {
            throw new GitCommandException(
                "An earlier cherry-pick or revert left a list of commits behind. Nothing was changed; open the dialog again.", NoResult, isRefusal: true);
        }

        (await git.RunAsync(["cherry-pick", "--quit"])).EnsureSuccess("Git could not clear the earlier cherry-pick's list.");
    }

    private static async Task<string> HeadAsync(RebaseGit git, string verb) =>
        await git.CommitIdAsync("HEAD")
        ?? throw new GitCommandException($"This branch has no commits yet, so there is nothing to {verb}.", NoResult, isRefusal: true);

    private static async Task<(RebaseCommit Commit, string[] Parents)> ReadCommitAsync(RebaseGit git, string commitId)
    {
        if (!CommitActionCommand.IsCommitId(commitId))
        {
            throw new ArgumentException($"'{commitId}' is not a commit id.", nameof(commitId));
        }

        var shown = await git.RunAsync(["log", "-1", "--no-color", "--format=%H%x00%P%x00%s", commitId + "^{commit}", "--"]);
        var parts = shown.StandardOutput.TrimEnd('\n', '\r').Split('\0');
        if (shown.ExitCode != 0 || parts.Length != 3)
        {
            throw new GitCommandException($"{OperationFiles.ShortId(commitId)} no longer names a commit. Refresh and choose again.", shown, isRefusal: true);
        }

        return (new RebaseCommit(parts[0], parts[2]), parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
