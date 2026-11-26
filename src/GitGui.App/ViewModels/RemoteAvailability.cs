using GitGui.Application.Remote;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// Explains why a remote action is unavailable. A hint only: each workflow re-checks against fresh state,
/// and pull reuses the workflow's own refusal rules so the two cannot drift apart.
/// </summary>
public static class RemoteAvailability
{
    public static string? Reason(RepositorySnapshot? snapshot, bool isBusy)
    {
        if (snapshot is null)
        {
            return "Open a repository first.";
        }

        if (isBusy)
        {
            return "Another operation is running.";
        }

        return snapshot.IsStale ? "Status is outdated. Refresh (F5) first." : null;
    }

    public static string? PullReason(RepositorySnapshot? snapshot, bool isBusy) =>
        Reason(snapshot, isBusy) ?? PullWorkflow.Refusal(snapshot!.Status);

    /// <summary>"Pull" with the number of commits waiting upstream (as of the last fetch), if any.</summary>
    public static string PullLabel(RepositorySnapshot? snapshot) =>
        snapshot?.Status.Branch is { HasUpstream: true, BehindBy: > 0 } branch ? $"Pull ↓{branch.BehindBy}" : "Pull";

    public static string? PushReason(RepositorySnapshot? snapshot, bool isBusy) =>
        Reason(snapshot, isBusy) ?? PushWorkflow.Refusal(snapshot!.Status);

    /// <summary>"Publish" for a branch with no upstream, otherwise "Push" (the count is the badge).</summary>
    public static string PushLabel(RepositorySnapshot? snapshot) =>
        snapshot?.Status.Branch is { HasUpstream: false, IsUnborn: false, IsDetached: false } ? "Publish" : "Push";

    /// <summary>The number of local commits to send (as of the last fetch), or null when there are none.</summary>
    public static string? PushBadge(RepositorySnapshot? snapshot) =>
        snapshot?.Status.Branch is { HasUpstream: true, AheadBy: > 0 } branch ? branch.AheadBy.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>What Pull does, shown when it is available (the reason replaces it when it is not).</summary>
    public static string PullExplanation(RepositorySnapshot? snapshot) =>
        $"Pull (fast-forward only): brings in {snapshot?.Status.Branch.Upstream ?? "the upstream"}'s new commits without merging or rebasing. If your branch has diverged, nothing changes and you are told why.";

    public static string PushExplanation(RepositorySnapshot? snapshot) => snapshot?.Status.Branch is { HasUpstream: false } branch
        ? $"Publish {branch.Head} to the remote and track it. Never forced."
        : $"Push your commits to {snapshot?.Status.Branch.Upstream ?? "the upstream"}. Never forced; if the remote has new commits, nothing changes and you are told.";
}
