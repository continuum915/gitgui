using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Explains why the commit button is disabled. This is a hint only: the commit workflow independently
/// re-checks every condition against fresh repository state before running Git.
/// </summary>
public static class CommitAvailability
{
    public static string? Reason(RepositorySnapshot? snapshot, string summary, bool isBusy, bool amending = false)
    {
        if (snapshot is null)
        {
            return "Open a repository to commit.";
        }

        if (isBusy)
        {
            return "Another operation is running.";
        }

        if (snapshot.IsStale)
        {
            return "Status is outdated. Refresh (F5) before committing.";
        }

        if (snapshot.Status.InProgressOperation == GitOperationKind.Merge)
        {
            return MergeReason(snapshot.Status, summary, amending);
        }

        if (snapshot.Status.InProgressOperation != GitOperationKind.None)
        {
            // A rebase, cherry-pick or revert commits each step through Continue; so does an edit stop.
            return snapshot.Status.Operation?.StoppedToEdit == true
                ? "Stage your changes, then Continue from the bar above to add them to this commit."
                : "Continue from the bar above to commit this step.";
        }

        if (snapshot.Status.HasConflicts)
        {
            return "Resolve the conflicts before committing here.";
        }

        // Amending with nothing staged rewords the last commit.
        if (!amending && !snapshot.Status.Files.Any(file => file.HasStagedChange))
        {
            return "Nothing is staged. Stage files to include them in the commit.";
        }

        return string.IsNullOrWhiteSpace(summary) ? "Enter a commit summary." : null;
    }

    // A merge is finished by committing it once no conflicts are left; nothing needs to be staged.
    private static string? MergeReason(GitRepositoryStatus status, string summary, bool amending)
    {
        var conflicts = status.Files.Count(file => file.IsUnmerged);
        if (amending)
        {
            return "Commit or abort the merge before amending.";
        }

        if (conflicts > 0)
        {
            return conflicts == 1 ? "Resolve 1 conflict first" : $"Resolve {conflicts} conflicts first";
        }

        return string.IsNullOrWhiteSpace(summary) ? "Enter a commit summary." : null;
    }

    /// <summary>The commit button's label: what a commit would do right now.</summary>
    public static string Label(RepositorySnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return "Commit";
        }

        if (snapshot.Status.InProgressOperation == GitOperationKind.Merge)
        {
            return "Commit merge";
        }

        var count = snapshot.Status.Files.Count(file => file.HasStagedChange);
        if (count == 0)
        {
            return "Stage changes to commit";
        }

        var branch = snapshot.Status.Branch;
        var target = branch.IsDetached ? "detached HEAD" : branch.Head;
        return $"Commit {count} {(count == 1 ? "file" : "files")} to {target}";
    }
}
