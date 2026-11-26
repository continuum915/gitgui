using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Runs a reset (after the backup stash for a hard one) and its Undo.
/// The backup is the Discard backup (<see cref="IGitDiscardService.BackUpAsync"/>): tracked files and the index only.
/// </summary>
internal static class ResetRunner
{
    private static readonly GitCommandResult NoResult = new(1, string.Empty, string.Empty);

    public static async Task<ResetResult> RunAsync(
        RebaseGit git, IGitDiscardService backups, string root, ResetRequest request, CancellationToken token)
    {
        var arguments = CommitActionCommand.Reset(request);
        var (head, target) = await ResetPreviewReader.ResolveAsync(git, request.TargetId);
        var branch = await ResetPreviewReader.BranchAsync(git);
        string? backup = null;
        if (request is { Mode: ResetMode.Hard, BackUp: true } && (await ResetPreviewReader.LostPathsAsync(git)).Count > 0)
        {
            await backups.BackUpAsync(root, CommitActionCommand.ResetBackupMessage(target), git.Executable, token);
            backup = "stash@{0}";
        }

        var result = await git.RunAsync(arguments);
        result.EnsureSuccess(backup is null
            ? "Git could not reset the branch."
            : $"Git could not reset the branch. Your uncommitted changes are backed up in {backup}.");
        return new ResetResult(head, backup) { Branch = branch };
    }

    /// <summary>Puts the branch back at <see cref="ResetResult.OldHeadId"/>; refused unless HEAD is still at the target on the same branch.</summary>
    public static async Task UndoAsync(RebaseGit git, ResetRequest request, ResetResult reset)
    {
        var arguments = CommitActionCommand.UndoReset(request, reset);
        var head = await git.CommitIdAsync("HEAD");
        var target = await git.CommitIdAsync(request.TargetId);
        var branch = await ResetPreviewReader.BranchAsync(git);
        if (head is null || head != target || branch != reset.Branch)
        {
            throw new GitCommandException(
                "HEAD has moved since the reset, so Undo could lose that work. Nothing was changed; the old commit is "
                + $"{OperationFiles.ShortId(reset.OldHeadId)} (git reflog).",
                NoResult,
                isRefusal: true);
        }

        (await git.RunAsync(arguments)).EnsureSuccess("Git could not undo the reset.");
    }
}
