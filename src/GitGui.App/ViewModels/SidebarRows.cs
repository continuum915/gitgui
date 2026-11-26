using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>A local branch in the sidebar. Clicking it switches to it, or opens the worktree that holds it.</summary>
public sealed class SidebarBranchRow
{
    public SidebarBranchRow(GitBranch branch, string? openRoot = null)
    {
        Row = new BranchRowViewModel(branch);
        WorktreeName = branch.WorktreePath is { } path ? ShortWorktreeName(path, openRoot) : null;
        Badge = string.Join(" ", new[] { branch.Ahead > 0 ? $"↑{branch.Ahead}" : null, branch.Behind > 0 ? $"↓{branch.Behind}" : null }.OfType<string>());
        Tooltip = TooltipFor(branch);
    }

    /// <summary>The picker's row type, which the switch and delete commands take.</summary>
    public BranchRowViewModel Row { get; }

    public string Name => Row.Name;

    public bool IsCurrent => Row.IsCurrent;

    public bool IsHeldElsewhere => Row.Branch.IsCheckedOutElsewhere;

    public string? WorktreePath => Row.Branch.WorktreePath;

    /// <summary>The folder name of the worktree that has this branch checked out, for its "open" pill.</summary>
    public string? WorktreeName { get; }

    /// <summary>"↑1 ↓2" against the upstream (as of the last fetch), or empty when level or untracked.</summary>
    public string Badge { get; }

    public bool HasBadge => Badge.Length > 0;

    public string Tooltip { get; }

    public bool CanDelete => !IsCurrent && !IsHeldElsewhere;

    public bool IsFree => !IsCurrent && !IsHeldElsewhere;

    /// <summary>The row menu's dialogs (Rename…, Set upstream…, Delete…). A context menu is its own popup, so it reaches them through the row.</summary>
    public BranchEditDialogs? Edit { get; init; }

    /// <summary>The row menu's Delete… tooltip: what it does, or why it is unavailable.</summary>
    public string DeleteTooltip => IsCurrent ? "This is the branch you are on. Switch to another branch before deleting it."
        : WorktreePath is { } path ? $"Checked out in the worktree at {path}, so it cannot be deleted."
        : $"Delete {Name}…";

    /// <summary>
    /// A short label for a sibling worktree: worktrees made as "ledger-service.rounding" next to "ledger-service.limits"
    /// share the clone's name, so only "rounding" is shown. Anything else keeps its folder name.
    /// </summary>
    public static string ShortWorktreeName(string path, string? openRoot)
    {
        var name = FolderName(path);
        var open = openRoot is null ? string.Empty : FolderName(openRoot);
        var dot = open.IndexOf('.');
        var prefix = (dot > 0 ? open[..dot] : open) + ".";
        return prefix.Length > 1 && name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : name;
    }

    internal static string FolderName(string path) => path.TrimEnd('/', '\\')[(path.TrimEnd('/', '\\').LastIndexOfAny(['/', '\\']) + 1)..];

    private static string TooltipFor(GitBranch branch)
    {
        if (branch.WorktreePath is { } path)
        {
            return $"{branch.Name} is checked out in the worktree at {path}. A branch can be checked out in only one worktree at a time. Click to open that worktree.";
        }

        var tracking = branch switch
        {
            { UpstreamGone: true } => $"{branch.Upstream} no longer exists on the remote.",
            { Upstream: null } => "No upstream.",
            _ => $"Tracks {branch.Upstream}: {branch.Ahead} to push, {branch.Behind} to pull (as of the last fetch)."
        };
        return branch.IsCurrent ? $"Current branch. {tracking}" : $"{tracking} Click to switch to {branch.Name}.";
    }
}

/// <summary>
/// A remote-tracking branch row: "main" under "origin". Clicking it, or its hover ↓ button, does what <see cref="Target"/>
/// says: create a local tracking branch, switch to the one that tracks it, or open the worktree holding that one.
/// </summary>
public sealed class SidebarRemoteBranch
{
    public SidebarRemoteBranch(RemoteCheckoutTarget target, IReadOnlyList<GitBranch> locals, string? openRoot)
    {
        Target = target;
        Tracking = target.TrackedBy is { } name ? locals.FirstOrDefault(branch => branch.Name == name) : null;
        WorktreeName = Tracking?.WorktreePath is { } path ? SidebarBranchRow.ShortWorktreeName(path, openRoot) : null;
    }

    public RemoteCheckoutTarget Target { get; }

    /// <summary>The row menu's dialogs (Delete on origin…). A context menu is its own popup, so it reaches them through the row.</summary>
    public BranchEditDialogs? Edit { get; init; }

    /// <summary>The remote-tracking branch, which the row menu's Delete on origin… takes.</summary>
    public GitBranch Branch => Target.Remote;

    /// <summary>"Delete on origin…".</summary>
    public string DeleteOnRemoteLabel => RemoteBranchDeleteText.MenuLabel(Target.Remote.Remote ?? "the remote");

    /// <summary>The local branch that already tracks this one, if any.</summary>
    public GitBranch? Tracking { get; }

    /// <summary>The name without its remote: "feature/limits".</summary>
    public string Name => Target.Remote.ShortName;

    public string FullName => Target.Remote.Name;

    /// <summary>The tracking local branch is the one checked out here: clicking opens the picker, as for that branch's row, and there is no ↓ button.</summary>
    public bool IsCheckedOut => Tracking is { IsCurrent: true };

    /// <summary>The tracking local branch is checked out in another worktree, which choosing the row opens.</summary>
    public string? WorktreePath => Tracking?.WorktreePath;

    public string? WorktreeName { get; }

    /// <summary>
    /// The dim text shown on hover when choosing the row does something other than the obvious: "switches to main", "open ledger-service",
    /// "feature/limits exists · choose a name". Empty when it creates the branch of the same name, which the row already says.
    /// </summary>
    public string Hint => IsCheckedOut ? $"checked out as {Tracking!.Name}"
        : WorktreeName is { } worktree ? $"open {worktree}"
        : Tracking is not null || Target.Taken is not null ? Target.Hint
        : string.Empty;

    public bool HasHint => Hint.Length > 0;

    public string Tooltip => IsCheckedOut ? $"{FullName} is tracked by {Tracking!.Name}, the current branch. Click to choose another branch."
        : WorktreePath is { } path ? $"{FullName} is tracked by {Tracking!.Name}, checked out in the worktree at {path}. Click to open that worktree."
        : Tracking is not null ? $"{FullName} is tracked by {Tracking.Name}. Click to switch to {Tracking.Name}."
        : Target.Taken is not null ? $"{FullName}, as of the last fetch. A local {Target.LocalName} already exists: click to choose another name."
        : $"{FullName}, as of the last fetch. Click to create {Target.LocalName}, tracking it, and switch to it.";
}

/// <summary>A remote in the sidebar, expandable to list its branches.</summary>
public sealed partial class SidebarRemoteGroup : ObservableObject
{
    [ObservableProperty]
    private bool _isExpanded = true;

    public SidebarRemoteGroup(string name, IReadOnlyList<SidebarRemoteBranch> branches)
    {
        Name = name;
        Branches = branches;
    }

    public string Name { get; }

    public IReadOnlyList<SidebarRemoteBranch> Branches { get; }

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;
}

/// <summary>A stash in the sidebar: its message, the branch it was made on and how long ago. Clicking it shows it in the main pane.</summary>
public sealed partial class SidebarStashRow : ObservableObject
{
    /// <summary>The main pane shows this stash.</summary>
    [ObservableProperty]
    private bool _isSelected;

    public SidebarStashRow(GitStash stash, DateTimeOffset now)
    {
        Stash = stash;
        Age = RelativeAge.Short(stash.Date, now);
        var made = stash.Date.LocalDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        Tooltip = $"{stash.Ref} · {(stash.Branch is { } branch ? $"on {branch} · " : string.Empty)}{made}\n{stash.Subject}";
    }

    public GitStash Stash { get; }

    public string Message => Stash.Message;

    public string? Branch => Stash.Branch;

    public bool HasBranch => Stash.Branch is not null;

    /// <summary>A backup the discard made before throwing changes away.</summary>
    public bool IsBackup => Stash.IsBackup;

    /// <summary>Compact age: "5m", "2h", "3d".</summary>
    public string Age { get; }

    public string Tooltip { get; }
}
