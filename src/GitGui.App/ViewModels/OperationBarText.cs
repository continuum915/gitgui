using GitGui.Application.Merge;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>The operation bar's wording and its abort confirmation.</summary>
public static class OperationBarText
{
    public static string Title(GitRepositoryStatus status, GitOperationProgress operation) => operation.Kind switch
    {
        GitOperationKind.Merge => $"Merging {operation.Source ?? "a branch"} into {Current(status)}",
        GitOperationKind.Rebase => $"Rebasing {operation.Branch ?? "detached HEAD"}" + (operation.Onto is { } onto ? $" onto {onto}" : string.Empty),
        GitOperationKind.CherryPick => $"Cherry-picking {operation.Source ?? "a commit"}",
        _ => $"Reverting {operation.Source ?? "a commit"}"
    };

    /// <summary>"step 3 of 7 · 2 conflicts left", "1 more after this", "all conflicts resolved", or empty.</summary>
    public static string Detail(GitRepositoryStatus status, GitOperationProgress operation)
    {
        var conflicts = status.Files.Count(file => file.IsUnmerged);
        var step = operation is { Kind: GitOperationKind.Rebase, Step: > 0, Total: > 0 } ? $"step {operation.Step} of {operation.Total}" : null;
        var action = StepAction(operation);
        var more = operation is { Kind: GitOperationKind.CherryPick or GitOperationKind.Revert, Remaining: > 0 } ? $"{operation.Remaining} more after this" : null;
        var left = conflicts switch
        {
            0 when operation.Kind == GitOperationKind.Merge => "all conflicts resolved",
            0 => null,
            1 => "1 conflict left",
            _ => $"{conflicts} conflicts left"
        };
        return string.Join(" · ", new[] { step, action, more, left }.OfType<string>());
    }

    /// <summary>An interactive rebase's step in plan terms: "rewording a1b2c3d", "stopped to edit a1b2c3d"; null for a plain pick.</summary>
    public static string? StepAction(GitOperationProgress operation)
    {
        var id = operation.CurrentCommitId is { Length: >= 7 } full ? full[..7] : "this commit";
        return operation switch
        {
            { StoppedToEdit: true } => $"stopped to edit {id}",
            { CurrentAction: RebaseAction.Reword } => $"rewording {id}",
            { CurrentAction: RebaseAction.Squash } => $"squashing {id}",
            { CurrentAction: RebaseAction.Fixup } => $"fixing up {id}",
            _ => null
        };
    }

    /// <summary>How to go on: a merge finishes by committing it; a rebase, cherry-pick or revert by Continue in the bar.</summary>
    public static string Hint(GitRepositoryStatus status, GitOperationProgress operation) => operation.Kind switch
    {
        _ when status.Files.Any(file => file.IsUnmerged) => "Resolve each conflict below, then Mark resolved.",
        _ when operation.StoppedToEdit => "Change files and stage them, then Continue to add them to this commit.",
        _ when IsEmptyPick(status, operation) => RebaseMessages.Empty(operation),
        GitOperationKind.Merge => "Commit the merge to finish it.",
        _ => "Continue commits this step with its original message."
    };

    /// <summary>
    /// A cherry-pick or revert paused at a commit with nothing left to commit (no conflicts, nothing staged): Continue cannot
    /// commit it, so the bar says so and Skip is the way on.
    /// </summary>
    public static bool IsEmptyPick(GitRepositoryStatus status, GitOperationProgress operation) =>
        operation.Kind is GitOperationKind.CherryPick or GitOperationKind.Revert
        && !status.Files.Any(file => file.IsUnmerged || file.HasStagedChange);

    public static string AbortTitle(GitRepositoryStatus status, GitOperationProgress operation) => operation.Kind switch
    {
        GitOperationKind.Merge => $"Abort the merge of {operation.Source ?? "the branch"}?",
        GitOperationKind.Rebase => $"Abort the rebase of {operation.Branch ?? "detached HEAD"}?",
        _ => $"Abort the {operation.Kind.Noun()} of {operation.Source ?? "the commit"}?"
    };

    /// <summary>What an abort throws away, and where the branch ends up.</summary>
    public static string AbortLoss(GitRepositoryStatus status, GitOperationProgress operation) => operation.Kind switch
    {
        GitOperationKind.Merge =>
            $"{Current(status)} goes back to {Short(status.Branch.HeadId)}. Conflict resolutions and edits made to merged files since the merge started are lost.",
        GitOperationKind.Rebase =>
            $"{operation.Branch ?? "HEAD"} goes back to {Short(operation.OriginalHead)}, where it was before the rebase. Commits already replayed and any resolutions are dropped.",
        _ => $"The changes from {operation.Source ?? "the commit"} that are not committed yet, and any conflict resolutions, are lost."
    };

    /// <summary>
    /// The bar while restored uncommitted changes conflict and nothing is in progress: "Your uncommitted edits conflict
    /// with 10 commits pulled from origin/master", or "… conflict with master".
    /// </summary>
    public static string UncommittedTitle(GitRepositoryStatus status, GitUncommittedConflict uncommitted)
    {
        if (!uncommitted.IsAutostash)
        {
            return $"Your uncommitted edits conflict with {Current(status)}";
        }

        var from = status.Branch is { HasUpstream: true, Upstream: { Length: > 0 } upstream } ? upstream : Current(status);
        return uncommitted.NewCommits > 0
            ? $"Your uncommitted edits conflict with {MergeMessages.Count(uncommitted.NewCommits, "commit")} pulled from {from}"
            : $"Your uncommitted edits conflict with what was pulled from {from}";
    }

    /// <summary>"Left: pulled (origin/master · 10 new commits) · right: your edits (stash@{0})".</summary>
    public static string Sides(ConflictLabels labels) =>
        $"Left: {Side(labels.Ours, labels.OursDetail)} · right: {Side(labels.Theirs, labels.TheirsDetail)}";

    /// <summary>"3 conflicts left", "1 conflict left", or empty.</summary>
    public static string ConflictsLeft(GitRepositoryStatus status) => status.Files.Count(file => file.IsUnmerged) switch
    {
        0 => string.Empty,
        1 => "1 conflict left",
        var count => $"{count} conflicts left"
    };

    /// <summary>The bar after the last conflict of a pull's restored stash was resolved: Git still keeps that stash.</summary>
    public static string KeptHint(GitUncommittedConflict kept) =>
        $"Git kept the stash '{kept.StashMessage}' as a copy. Drop it once you have what you need.";

    private static string Side(string name, string detail) => detail.Length == 0 ? name : $"{name} ({detail})";

    private static string Current(GitRepositoryStatus status) => status.Branch.IsDetached ? "detached HEAD" : status.Branch.Head;

    private static string Short(string? id) => id is { Length: >= 7 } ? id[..7] : "where it started";
}
