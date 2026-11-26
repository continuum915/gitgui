using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Application.Preferences;

/// <summary>Preference values plus an independent, non-fatal warning about load/save problems.</summary>
public sealed record PreferencesResult(
    string? CurrentRepositoryPath,
    IReadOnlyList<string> RecentRepositories,
    string? Warning = null)
{
    public ThemePreference Theme { get; init; } = ThemePreference.System;

    public DiffLayout DiffLayout { get; init; } = DiffLayout.Unified;

    public bool SidebarHidden { get; init; }

    public PaneWidths PaneWidths { get; init; } = PaneWidths.Default;

    public IReadOnlyList<string> RecentCommands { get; init; } = Array.Empty<string>();

    public MergeMode MergeMode { get; init; } = MergeMode.Default;

    public ConflictLayout ConflictLayout { get; init; } = ConflictLayout.Default;

    public bool CherryPickSourceLine { get; init; }

    public IReadOnlyList<RepositoryGroup> RepositoryGroups { get; init; } = Array.Empty<RepositoryGroup>();
    public FileHistoryOptions FileHistory { get; init; } = FileHistoryOptions.Default;

    public IReadOnlyList<SavedIdentity> Identities { get; init; } = Array.Empty<SavedIdentity>();
}
