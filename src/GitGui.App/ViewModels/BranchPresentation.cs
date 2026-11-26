using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>Display text for the branch/context line. Ahead/behind is relative to locally known refs only.</summary>
public static class BranchPresentation
{
    public static string Branch(RepositorySnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return "No repository open";
        }

        var head = string.IsNullOrWhiteSpace(snapshot.Status.Branch.Head) ? "(unknown)" : snapshot.Status.Branch.Head;
        return snapshot.Status.Branch.IsUnborn ? $"{head} (no commits yet)" : head;
    }

    /// <summary>The most important state the user should know about, or empty when the repository is ordinary.</summary>
    public static string Note(RepositorySnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return string.Empty;
        }

        if (snapshot.IsStale)
        {
            return "Status is outdated - press F5 to refresh.";
        }

        if (snapshot.Status.InProgressOperation != GitOperationKind.None)
        {
            return $"{snapshot.Status.InProgressOperation.WithArticle()} is in progress - finish it, or abort it from the bar above.";
        }

        return snapshot.Status.HasConflicts ? "Merge conflicts need resolving in your merge tool." : string.Empty;
    }
}
