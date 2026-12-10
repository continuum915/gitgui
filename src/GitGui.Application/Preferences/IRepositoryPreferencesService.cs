using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Application.Preferences;

public interface IRepositoryPreferencesService
{
    /// <summary>Loads saved selections. Failure yields empty values plus a warning, never an exception.</summary>
    Task<PreferencesResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Remembers a successful selection (newest first, deduplicated, limited to eight).</summary>
    Task<PreferencesResult> RecordSelectionAsync(string repositoryRoot, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the app's options (<paramref name="change"/> turns the current settings into the new ones; out-of-range values
    /// become defaults), keeping every other saved preference. A failed save keeps the change for this session and warns.
    /// </summary>
    Task<PreferencesResult> UpdateSettingsAsync(Func<AppSettings, AppSettings> change, CancellationToken cancellationToken = default);

    /// <summary>Remembers whether the sidebar is collapsed, keeping every other saved preference.</summary>
    Task<PreferencesResult> SetSidebarHiddenAsync(bool hidden, CancellationToken cancellationToken = default);

    /// <summary>Remembers the splitter positions, keeping every other saved preference.</summary>
    Task<PreferencesResult> SetPaneWidthsAsync(PaneWidths widths, CancellationToken cancellationToken = default);

    /// <summary>Remembers the command palette's recently used commands, keeping every other saved preference.</summary>
    Task<PreferencesResult> SetRecentCommandsAsync(IReadOnlyList<string> commands, CancellationToken cancellationToken = default);

    /// <summary>Remembers the merge dialog's mode, keeping every other saved preference.</summary>
    Task<PreferencesResult> SetMergeModeAsync(MergeMode mode, CancellationToken cancellationToken = default);

    /// <summary>Remembers the conflict editor's view, keeping every other saved preference.</summary>
    Task<PreferencesResult> SetConflictLayoutAsync(ConflictLayout layout, CancellationToken cancellationToken = default);

    /// <summary>Remembers the cherry-pick dialog's "cherry picked from" choice (<c>-x</c>), keeping every other saved preference.</summary>
    Task<PreferencesResult> SetCherryPickSourceLineAsync(bool add, CancellationToken cancellationToken = default);

    /// <summary>Remembers where the Ignore dialog wrote, keeping every other saved preference.</summary>
    Task<PreferencesResult> SetIgnoreDestinationAsync(IgnoreDestination destination, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the repository groups (normalized), keeping every other saved preference. When the save fails the previous groups are
    /// kept, so a later save never writes groups the user was told were not saved.
    /// </summary>
    Task<PreferencesResult> SetRepositoryGroupsAsync(IReadOnlyList<RepositoryGroup> groups, CancellationToken cancellationToken = default);
    /// <summary>Remembers the File tab's Diff/Blame view and Ignore whitespace, keeping every other saved preference.</summary>
    Task<PreferencesResult> SetFileHistoryOptionsAsync(FileHistoryOptions options, CancellationToken cancellationToken = default);

    /// <summary>Replaces the saved identities, keeping every other saved preference. When the save fails the previous list is kept.</summary>
    Task<PreferencesResult> SetIdentitiesAsync(IReadOnlyList<SavedIdentity> identities, CancellationToken cancellationToken = default);
}
