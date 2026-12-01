namespace GitGui.Domain.Git;

/// <summary>
/// Conflicts with no merge, rebase, cherry-pick or revert in progress: Git put uncommitted changes back on top of HEAD
/// (restoring a stash, often the automatic one a pull makes) and they clashed. Git's stage 2 ("ours") is HEAD, what is
/// committed; stage 3 ("theirs") is the uncommitted changes.
/// </summary>
/// <param name="StashId">The newest stash's full id, which the changes most likely came from (Git keeps a stash whose restore conflicted); null when there is none.</param>
/// <param name="StashSubject">Git's subject of that stash ("On master: SmartGit: automatic stash on Pull.").</param>
/// <param name="StashMessage">The message to show ("SmartGit: automatic stash on Pull.").</param>
/// <param name="IsAutostash">The stash is one a pull made by itself (Git's "autostash", SmartGit's "automatic stash"), so it is almost certainly where these changes came from.</param>
/// <param name="NewCommits">Commits HEAD gained since the stash was made (from its first parent); 0 when unknown.</param>
public sealed record GitUncommittedConflict(string? StashId, string? StashSubject, string? StashMessage, bool IsAutostash, int NewCommits)
{
    /// <summary>No stash to name: the changes came from somewhere else (for example <c>git checkout -m</c>).</summary>
    public static GitUncommittedConflict WithoutStash { get; } = new(null, null, null, false, 0);

    public bool HasStash => StashId is not null;

    /// <summary>The stash as the stash list reads it (index 0, the newest), for Drop.</summary>
    public GitStash? Stash => StashId is null
        ? null
        : new GitStash(0, StashId, StashSubject ?? string.Empty, [], DateTimeOffset.MinValue) { Message = StashMessage ?? StashSubject ?? string.Empty };

    /// <summary>"automatic stash", "autostash": the stash subjects a pull leaves (Git's own, SmartGit's).</summary>
    public static bool LooksLikeAutostash(string subject) =>
        subject.Contains("autostash", StringComparison.OrdinalIgnoreCase)
        || subject.Contains("automatic stash", StringComparison.OrdinalIgnoreCase);
}
