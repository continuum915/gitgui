using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One line of the branch picker.</summary>
public sealed class BranchRowViewModel
{
    public BranchRowViewModel(GitBranch branch)
    {
        Branch = branch;
        Meta = $"{branch.ShortTipId}  ·  {branch.TipSubject}";
        Tracking = TrackingText(branch);
    }

    public GitBranch Branch { get; }

    /// <summary>For a remote branch: what choosing it does. Null for local branches.</summary>
    public RemoteCheckoutTarget? Target { get; init; }

    public string Name => Branch.Name;

    public bool IsCurrent => Branch.IsCurrent;

    public string Meta { get; }

    /// <summary>Upstream and ahead/behind as of the last fetch; empty for remote branches.</summary>
    public string Tracking { get; }

    private static string TrackingText(GitBranch branch)
    {
        if (branch.IsRemote)
        {
            return string.Empty;
        }

        if (branch.UpstreamGone)
        {
            return $"{branch.Upstream} no longer exists on the remote";
        }

        return branch.Upstream is null
            ? "no upstream"
            : $"{branch.Upstream}  ·  ahead {branch.Ahead}, behind {branch.Behind}";
    }
}
