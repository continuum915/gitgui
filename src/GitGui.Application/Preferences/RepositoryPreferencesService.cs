using GitGui.Application.Abstractions;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Application.Preferences;

public sealed class RepositoryPreferencesService : IRepositoryPreferencesService
{
    private readonly IAppStateStore _store;
    private readonly IGitRepositoryLocator _locator;
    private string? _current;
    private IReadOnlyList<string> _recents = Array.Empty<string>();
    private AppSettings _settings = AppSettings.Default;
    private bool _sidebarHidden;
    private PaneWidths _paneWidths = PaneWidths.Default;
    private IReadOnlyList<string> _recentCommands = Array.Empty<string>();
    private MergeMode _mergeMode;
    private ConflictLayout _conflictLayout = ConflictLayout.Default;
    private bool _cherryPickSourceLine;
    private IgnoreDestination _ignoreDestination;
    private IReadOnlyList<RepositoryGroup> _groups = Array.Empty<RepositoryGroup>();
    private FileHistoryOptions _fileHistory = FileHistoryOptions.Default;
    private IReadOnlyList<SavedIdentity> _identities = Array.Empty<SavedIdentity>();

    public RepositoryPreferencesService(IAppStateStore store, IGitRepositoryLocator locator)
    {
        _store = store;
        _locator = locator;
    }

    public async Task<PreferencesResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var state = await _store.LoadAsync(cancellationToken);
            _current = state.CurrentRepositoryPath;
            _recents = RecentRepositoryList.Normalize(state.RecentRepositoryPaths.Where(_locator.CandidateDirectoryExists));
            _settings = AppSettings.From(state);
            _sidebarHidden = state.SidebarHidden;
            _paneWidths = state.PaneWidths ?? PaneWidths.Default;
            _recentCommands = state.RecentCommands ?? Array.Empty<string>();
            _mergeMode = state.MergeMode;
            _conflictLayout = state.ConflictLayout ?? ConflictLayout.Default;
            _cherryPickSourceLine = state.CherryPickSourceLine;
            _ignoreDestination = Enum.IsDefined(state.IgnoreDestination) ? state.IgnoreDestination : IgnoreDestination.Repository;
            _groups = RepositoryGroupList.Normalize(state.RepositoryGroups ?? Array.Empty<RepositoryGroup>());
            _fileHistory = state.FileHistory ?? FileHistoryOptions.Default;
            _identities = state.Identities ?? Array.Empty<SavedIdentity>();
            return Result(state.CurrentRepositoryPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result(null, $"Saved preferences could not be read: {exception.Message}");
        }
    }

    public async Task<PreferencesResult> RecordSelectionAsync(
        string repositoryRoot,
        CancellationToken cancellationToken = default)
    {
        _current = repositoryRoot;
        _recents = RecentRepositoryList.Add(_recents, repositoryRoot);
        return await SaveAsync("Recent repositories could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> UpdateSettingsAsync(Func<AppSettings, AppSettings> change, CancellationToken cancellationToken = default)
    {
        _settings = change(_settings).Normalized();
        return await SaveAsync("Settings could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetSidebarHiddenAsync(bool hidden, CancellationToken cancellationToken = default)
    {
        _sidebarHidden = hidden;
        return await SaveAsync("The sidebar setting could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetPaneWidthsAsync(PaneWidths widths, CancellationToken cancellationToken = default)
    {
        _paneWidths = widths;
        return await SaveAsync("The pane widths could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetRecentCommandsAsync(IReadOnlyList<string> commands, CancellationToken cancellationToken = default)
    {
        _recentCommands = commands.ToArray();
        return await SaveAsync("Recently used commands could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetMergeModeAsync(MergeMode mode, CancellationToken cancellationToken = default)
    {
        _mergeMode = Enum.IsDefined(mode) ? mode : MergeMode.Default;
        return await SaveAsync("The merge mode could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetConflictLayoutAsync(ConflictLayout layout, CancellationToken cancellationToken = default)
    {
        _conflictLayout = layout;
        return await SaveAsync("The conflict view could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetCherryPickSourceLineAsync(bool add, CancellationToken cancellationToken = default)
    {
        _cherryPickSourceLine = add;
        return await SaveAsync("The cherry-pick option could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetIgnoreDestinationAsync(IgnoreDestination destination, CancellationToken cancellationToken = default)
    {
        _ignoreDestination = Enum.IsDefined(destination) ? destination : IgnoreDestination.Repository;
        return await SaveAsync("The ignore file choice could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetRepositoryGroupsAsync(IReadOnlyList<RepositoryGroup> groups, CancellationToken cancellationToken = default)
    {
        var previous = _groups;
        _groups = RepositoryGroupList.Normalize(groups);
        var result = await SaveAsync("Repository groups could not be saved", cancellationToken);
        if (result.Warning is not null)
        {
            _groups = previous;
        }

        return result with { RepositoryGroups = _groups };
    }

    public async Task<PreferencesResult> SetFileHistoryOptionsAsync(FileHistoryOptions options, CancellationToken cancellationToken = default)
    {
        _fileHistory = options;
        return await SaveAsync("The file history view could not be saved", cancellationToken);
    }

    public async Task<PreferencesResult> SetIdentitiesAsync(IReadOnlyList<SavedIdentity> identities, CancellationToken cancellationToken = default)
    {
        var previous = _identities;
        _identities = identities.ToArray();
        var result = await SaveAsync("Saved identities could not be saved", cancellationToken);
        if (result.Warning is not null)
        {
            _identities = previous;
        }

        return result with { Identities = _identities };
    }

    // Every save writes the whole state, so one setting never drops another.
    private async Task<PreferencesResult> SaveAsync(string failure, CancellationToken cancellationToken)
    {
        try
        {
            await _store.SaveAsync(new AppState(_current, _recents) { Settings = _settings, SidebarHidden = _sidebarHidden, PaneWidths = _paneWidths, RecentCommands = _recentCommands, MergeMode = _mergeMode, ConflictLayout = _conflictLayout, CherryPickSourceLine = _cherryPickSourceLine, IgnoreDestination = _ignoreDestination, RepositoryGroups = _groups, FileHistory = _fileHistory, Identities = _identities }, cancellationToken);
            return Result(_current);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result(_current, $"{failure}: {exception.Message}");
        }
    }

    private PreferencesResult Result(string? current, string? warning = null) =>
        new(current, _recents, warning) { Settings = _settings, SidebarHidden = _sidebarHidden, PaneWidths = _paneWidths, RecentCommands = _recentCommands, MergeMode = _mergeMode, ConflictLayout = _conflictLayout, CherryPickSourceLine = _cherryPickSourceLine, IgnoreDestination = _ignoreDestination, RepositoryGroups = _groups, FileHistory = _fileHistory, Identities = _identities };
}
