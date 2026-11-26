namespace GitGui.Domain.Git;

/// <summary>
/// What a paused merge, rebase, cherry-pick or revert is doing, read from Git's state files with the status
///. Every detail is optional: a file Git did not write leaves it null or 0.
/// </summary>
public sealed record GitOperationProgress(GitOperationKind Kind)
{
    /// <summary>Merge: the branch being merged ("feature", "origin/main"), else MERGE_HEAD's short id. Cherry-pick/revert: the commit's short id.</summary>
    public string? Source { get; init; }

    /// <summary>Rebase: the branch being rebased, or null for a detached HEAD.</summary>
    public string? Branch { get; init; }

    /// <summary>Rebase: what it replays onto ("main", "origin/main~2"), else its short id.</summary>
    public string? Onto { get; init; }

    /// <summary>Rebase: the commit being replayed (1-based) and how many there are; 0 when unknown.</summary>
    public int Step { get; init; }

    public int Total { get; init; }

    /// <summary>Rebase: where the branch was before it started (what an abort returns to).</summary>
    public string? OriginalHead { get; init; }

    /// <summary>Git stashed uncommitted changes when it started; an abort (or finishing) puts them back.</summary>
    public bool HasAutostash { get; init; }

    /// <summary>
    /// Rebase, cherry-pick, revert: the full id of the commit being applied (REBASE_HEAD, else <c>rebase-merge/stopped-sha</c>
    /// or <c>rebase-apply/original-commit</c>; CHERRY_PICK_HEAD; REVERT_HEAD), or null when Git did not write one.
    /// </summary>
    public string? CurrentCommitId { get; init; }

    /// <summary>The subject of <see cref="CurrentCommitId"/>, for the Skip confirmation.</summary>
    public string? CurrentSubject { get; init; }

    /// <summary>
    /// Rebase: what the current step does in plan terms (an interactive rebase's reword or squash is a pick or fixup
    /// followed by the app's message line), or null when unknown. Plain rebase steps are <see cref="RebaseAction.Pick"/>.
    /// </summary>
    public RebaseAction? CurrentAction { get; init; }

    /// <summary>Rebase: paused after an <c>edit</c> step (Git's <c>rebase-merge/amend</c>), so Continue adds staged changes to that commit.</summary>
    public bool StoppedToEdit { get; init; }

    /// <summary>
    /// Cherry-pick, revert: how many commits of a multi-commit sequence come after the current one (<c>sequencer/todo</c>
    /// lists the current commit first); 0 for a single commit or when unknown.
    /// </summary>
    public int Remaining { get; init; }

    /// <summary>
    /// With <see cref="GitOperationKind.None"/>: an earlier cherry-pick or revert left its list of commits behind
    /// (<c>sequencer/</c> without CHERRY_PICK_HEAD or REVERT_HEAD, for example after a reset). A multi-commit cherry-pick
    /// fails until it is cleared (<c>git cherry-pick --quit</c>).
    /// </summary>
    public bool HasLeftoverList { get; init; }
}

public static class GitOperationKindText
{
    /// <summary>The operation as a lower-case noun: "merge", "rebase", "cherry-pick", "revert".</summary>
    public static string Noun(this GitOperationKind kind) => kind switch
    {
        GitOperationKind.CherryPick => "cherry-pick",
        _ => kind.ToString().ToLowerInvariant()
    };

    /// <summary>"A merge", "A rebase", "A cherry-pick", "A revert".</summary>
    public static string WithArticle(this GitOperationKind kind) => $"A {kind.Noun()}";
}
