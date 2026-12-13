using System.Globalization;
using GitGui.App.Palette;

namespace GitGui.App.ViewModels;

/// <summary>A worktree under its clone in the repository list, with the characters the filter matched.</summary>
public sealed record RepositoryListWorktree(WorktreeRow Row, IReadOnlyList<MatchRange> NameMatch, IReadOnlyList<MatchRange> BranchMatch)
{
    /// <summary>The clone is the open one, so a click goes through the sidebar's worktree list (which offers clean up for a missing one).</summary>
    public bool OfOpenClone { get; init; }

    /// <summary>Open, Explorer, Terminal, copy path; for the open clone also compare, remove and clean up.</summary>
    public IReadOnlyList<RepositoryGroupMenuItem> Menu { get; init; } = [];

    public string Name => Row.Name;

    public string Branch => Row.BranchText;

    public bool IsOpen => Row.IsOpen;

    public bool IsMain => Row.IsMain;

    public bool IsMissing => Row.IsMissing;

    public bool ShowsFolderIcon => !Row.IsOpen;

    /// <summary>The hover button compares with this worktree: another worktree of the open clone, with files.</summary>
    public bool ShowsCompare => OfOpenClone && !Row.IsOpen && Row.CanCompare;

    /// <summary>The hover button removes this worktree (never the main one); only the open clone's.</summary>
    public bool ShowsRemove => OfOpenClone && Row.CanRemove;

    public string Tooltip => Row.Tooltip;
}

/// <summary>
/// A clone in the repository list: its main worktree's folder name and colour, whether it is open or missing, and its worktrees,
/// shown only when expanded. <see cref="Path"/> is what a click opens: a group's member path, or the clone's most recent path.
/// </summary>
public sealed record RepositoryListClone(string Key, string Path, string Name)
{
    /// <summary>The characters the filter matched in <see cref="Name"/>.</summary>
    public IReadOnlyList<MatchRange> NameMatch { get; init; } = [];

    /// <summary>The clone's colour index (0, the open clone's, as in the title bar).</summary>
    public int Color { get; init; }

    public bool IsOpen { get; init; }

    public bool IsMissing { get; init; }

    public IReadOnlyList<RepositoryListWorktree> Worktrees { get; init; } = [];

    /// <summary>Every worktree of the clone, also when the filter shows fewer.</summary>
    public int WorktreeCount { get; init; } = 1;

    public bool IsExpanded { get; init; }

    /// <summary>The open worktree's name while the open clone is folded and that worktree is not the main one; else empty.</summary>
    public string OpenWorktree { get; init; } = string.Empty;

    /// <summary>The group's row when the clone is in one (a missing member opens the Remove from group dialog).</summary>
    public RepositoryGroupMemberRow? Member { get; init; }

    /// <summary>Open, Explorer, Terminal, copy path, worktree actions on the open clone, and the group actions.</summary>
    public IReadOnlyList<RepositoryGroupMenuItem> Menu { get; init; } = [];

    public bool HasWorktrees => WorktreeCount > 1;

    /// <summary>The open clone's row is selected while folded; unfolded, its open worktree's row is.</summary>
    public bool IsSelected => IsOpen && !IsExpanded;

    public bool ShowsCount => HasWorktrees && !IsExpanded;

    public bool ShowsOpenWorktree => OpenWorktree.Length > 0;

    public string Count => WorktreeCount.ToString(CultureInfo.InvariantCulture);

    public string ToggleTip => IsExpanded ? $"Hide the worktrees of {Name}" : $"Show the {WorktreeCount} worktrees of {Name}";

    public string Tooltip => IsMissing ? $"{Path} was not found." : IsOpen ? $"{Path}\nThe open repository." : $"{Path}\nClick to open it.";

    /// <summary>Up to two letters for the rail: the first letters of its words ("ledger-service" → LS), else its first two.</summary>
    public string Initials
    {
        get
        {
            var words = Name.Split(['-', '_', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
            var letters = words.Length > 1 ? string.Concat(words.Take(2).Select(word => word[0])) : Name.Length > 1 ? Name[..2] : Name;
            return letters.ToUpperInvariant();
        }
    }
}

/// <summary>A section of the repository list: a repository group, or the recent repositories outside every group.</summary>
public sealed record RepositoryListSection(string Name, bool Collapsed, IReadOnlyList<RepositoryListClone> Clones)
{
    /// <summary>The group's section in the repository menu, whose saved fold this one shares; null for Recent.</summary>
    public RepositoryGroupSection? Group { get; init; }

    public string Title => Name.ToUpperInvariant();

    public bool IsExpanded => !Collapsed;

    public string Count => Clones.Count.ToString(CultureInfo.InvariantCulture);

    public string ToggleTip => Collapsed ? $"Show the repositories in {Name}" : $"Hide the repositories in {Name}";
}

/// <summary>A clone in the collapsed rail; <see cref="StartsSection"/> draws a divider above the first clone of each later section.</summary>
public sealed record RepositoryRailItem(RepositoryListClone Repository, bool StartsSection);
