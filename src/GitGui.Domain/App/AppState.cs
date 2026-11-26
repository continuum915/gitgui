using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Domain.App;

public sealed record AppState(
    string? CurrentRepositoryPath,
    IReadOnlyList<string> RecentRepositoryPaths)
{
    public static AppState Empty { get; } = new(null, Array.Empty<string>());

    /// <summary>Window theme. Files written before this existed load as <see cref="ThemePreference.System"/>.</summary>
    public ThemePreference Theme { get; init; } = ThemePreference.System;

    /// <summary>Unified or Split diffs, shared by Changes, History and Compare. Older files load as Unified.</summary>
    public DiffLayout DiffLayout { get; init; } = DiffLayout.Unified;

    /// <summary>The sidebar was collapsed (Ctrl+B) when the app last saved its state.</summary>
    public bool SidebarHidden { get; init; }

    /// <summary>Splitter positions; null in files written before they were saved (the defaults apply).</summary>
    public PaneWidths? PaneWidths { get; init; }

    /// <summary>Commands last run from the command palette, newest first. Older files load with none.</summary>
    public IReadOnlyList<string> RecentCommands { get; init; } = Array.Empty<string>();

    /// <summary>The merge dialog's last mode. Older files load as <see cref="MergeMode.Default"/>.</summary>
    public MergeMode MergeMode { get; init; } = MergeMode.Default;

    /// <summary>The conflict editor's view; null in older files (side by side, no base).</summary>
    public ConflictLayout? ConflictLayout { get; init; }

    /// <summary>The cherry-pick dialog adds Git's "(cherry picked from commit …)" line (<c>-x</c>). Older files load unticked.</summary>
    public bool CherryPickSourceLine { get; init; }

    /// <summary>Repository groups in the repository menu, sorted by name. Older files load with none.</summary>
    public IReadOnlyList<RepositoryGroup> RepositoryGroups { get; init; } = Array.Empty<RepositoryGroup>();
    /// <summary>The File tab's Diff/Blame view and Ignore whitespace; null in older files (Diff, off).</summary>
    public FileHistoryOptions? FileHistory { get; init; }

    /// <summary>Saved identities. Older files load with none; older app versions ignore the field.</summary>
    public IReadOnlyList<SavedIdentity> Identities { get; init; } = Array.Empty<SavedIdentity>();
}
