using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

/// <summary>The refusal texts (and the switch toast's tail) the branch workflows share, so a name or a state is refused in the same words everywhere.</summary>
public static class BranchRefusals
{
    /// <summary>A merge, rebase, cherry-pick or revert is paused in the open worktree; switching (or creating and switching) waits for it.</summary>
    public static string? InProgress(RepositorySnapshot snapshot) => snapshot.Status.InProgressOperation == GitOperationKind.None
        ? null
        : $"{snapshot.Status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before switching branches.";

    public static string InvalidName(string name) =>
        $"'{name}' is not a valid branch name. Avoid spaces, '~', '^', ':', '?', '*', '[', '..', a leading '-', and a trailing '.' or '.lock'.";

    public static string Taken(string name) => $"A branch named '{name}' already exists. Choose another name; nothing was changed.";

    public static string Gone(string name) => $"Branch '{name}' no longer exists. Reopen the branch list.";

    public static string Moved(string name) => $"'{name}' has moved since you chose it. Reopen the branch list and review it again.";

    /// <summary>
    /// The toast's tail after a switch: uncommitted changes stay in the working tree across it, so say so, since they are not
    /// part of the new branch (" · your 2 changes came with you"; empty with none).
    /// </summary>
    public static string ChangesCame(RepositorySnapshot before) => before.Status.Files.Count switch
    {
        0 => string.Empty,
        1 => " · your 1 change came with you",
        var count => $" · your {count} changes came with you"
    };

    /// <summary>The local branch named exactly <paramref name="name"/>, or null.</summary>
    public static GitBranch? Local(IEnumerable<GitBranch> branches, string name) =>
        branches.FirstOrDefault(branch => !branch.IsRemote && branch.Name == name);
}
