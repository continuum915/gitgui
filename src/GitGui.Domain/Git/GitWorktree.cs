namespace GitGui.Domain.Git;

/// <summary>One worktree of a clone, as <c>git worktree list --porcelain</c> reports it.</summary>
/// <param name="Path">The worktree's folder, in the OS's form.</param>
/// <param name="HeadId">The commit checked out; empty for a bare entry or an unborn branch.</param>
/// <param name="Branch">The branch checked out ("feature/limits"), or null when detached or bare.</param>
public sealed record GitWorktree(string Path, string HeadId, string? Branch)
{
    /// <summary>The worktree that holds the clone's Git directory: the first one Git lists.</summary>
    public bool IsMain { get; init; }

    public bool IsBare { get; init; }

    public bool IsDetached => Branch is null && !IsBare;

    public bool IsLocked { get; init; }

    public string? LockReason { get; init; }

    /// <summary>The folder is gone (Git says prunable, or the folder does not exist): only Git's record of it is left.</summary>
    public bool IsMissing { get; init; }

    /// <summary>"rounding" for C:\src\ledger-service.rounding.</summary>
    public string FolderName
    {
        get
        {
            var trimmed = Path.TrimEnd('\\', '/');
            return trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        }
    }
}

/// <summary>How <c>git worktree add</c> gets its branch.</summary>
public enum WorktreeBranchMode
{
    /// <summary>A local branch no worktree has checked out.</summary>
    Existing,

    /// <summary>A new branch <see cref="GitWorktreeAdd.Branch"/> starting at <see cref="GitWorktreeAdd.StartPoint"/> (<c>-b</c>).</summary>
    New,

    /// <summary>A new branch tracking the remote branch <see cref="GitWorktreeAdd.StartPoint"/> ("origin/x"; <c>--track -b</c>).</summary>
    Track
}

/// <summary>A worktree to add: its folder and the branch to check out there.</summary>
public sealed record GitWorktreeAdd(string Path, string Branch, WorktreeBranchMode Mode, string? StartPoint = null);

/// <summary>How hard <c>git worktree remove</c> pushes.</summary>
public enum WorktreeRemoveForce
{
    /// <summary>Plain remove: Git refuses when there are changes or a lock.</summary>
    None,

    /// <summary><c>--force</c>: deletes uncommitted and untracked files.</summary>
    Changes,

    /// <summary><c>-f -f</c>: also removes a locked worktree.</summary>
    Locked
}

/// <summary>Uncommitted work in one worktree: changed tracked files and untracked files.</summary>
public sealed record GitChangeCount(int Changed, int Untracked)
{
    public int Total => Changed + Untracked;
}
