namespace GitGui.Domain.Git;

/// <summary>One entry of <c>git stash list</c>, newest first.</summary>
/// <param name="Index">The n of <c>stash@{n}</c> when the list was read. It shifts when a stash is added or dropped, so writes also check <see cref="Id"/>.</param>
/// <param name="Id">Full object id of the stash commit.</param>
/// <param name="Subject">Git's own subject, e.g. "WIP on main: 1a2b3c4 Fix login" or "On main: my message".</param>
/// <param name="ParentIds">HEAD when stashed, the index commit, and the untracked-files commit when made with -u.</param>
public sealed record GitStash(int Index, string Id, string Subject, IReadOnlyList<string> ParentIds, DateTimeOffset Date)
{
    /// <summary>The message the discard backup uses. It and the hard-reset backup start with <see cref="BackupPrefix"/>.</summary>
    public const string BackupMessage = "GitGui backup before discarding changes";

    /// <summary>The message Discard all's backup uses.</summary>
    public const string BackupAllMessage = "GitGui backup before discarding all changes";

    /// <summary>Every backup the app stores (Discard, hard reset) starts with this; such stashes are labelled as backups.</summary>
    public const string BackupPrefix = "GitGui backup before ";

    /// <summary>The branch it was made on, or null (detached HEAD, or a stash stored without one).</summary>
    public string? Branch { get; init; }

    /// <summary>The message to show: the user's own, or "WIP on main" for Git's default.</summary>
    public string Message { get; init; } = Subject;

    public string Ref => $"stash@{{{Index}}}";

    public string ShortId => Id.Length <= 8 ? Id : Id[..8];

    /// <summary>The commit holding the untracked files saved with <c>-u</c>, or null.</summary>
    public string? UntrackedId => ParentIds.Count > 2 ? ParentIds[2] : null;

    public bool IsBackup => Message.StartsWith(BackupPrefix, StringComparison.Ordinal);
}

/// <summary>How restoring a stash ended. A refusal (nothing changed) is a <see cref="GitCommandException"/> instead.</summary>
public enum GitStashApplyResult
{
    Clean,

    /// <summary>Applied with conflicts; Git keeps the stash, and the conflicted files are in the working tree.</summary>
    Conflicts
}

/// <summary>How re-applying the newest stash ended: as <see cref="GitStashApplyResult"/>, and whether the staged changes came back staged.</summary>
/// <param name="IndexKept">False when Git could not restore the index and the stash was applied without it (everything unstaged).</param>
public sealed record GitStashReapply(GitStashApplyResult Result, bool IndexKept);

/// <summary>A file in a stash: tracked changes come from the stash commit, untracked files from its third parent.</summary>
/// <param name="CommitId">The commit to read the file's diff from (the stash, or its untracked-files commit).</param>
public sealed record GitStashFile(GitCommitFile File, string CommitId, bool IsUntracked);

public sealed record GitStashDetails(GitStash Stash, IReadOnlyList<GitStashFile> Files);
