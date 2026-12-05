using GitGui.Application.Abstractions;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Infrastructure.Platform;

public sealed class JsonAppStateStore : IAppStateStore
{
    private readonly string _stateFilePath;

    public JsonAppStateStore(string? stateFilePath = null)
    {
        _stateFilePath = stateFilePath ?? StatePaths.File("state.json");
    }

    public async Task<AppState> LoadAsync(CancellationToken cancellationToken = default)
    {
        var state = await AtomicJsonFile.ReadAsync<AppState>(_stateFilePath, cancellationToken);
        if (state is null)
        {
            return AppState.Empty;
        }

        // Tolerate hand-edited or partial files: a missing list means "no recents", an unknown theme means System. A file written
        // before Settings existed has its top-level theme and layout moved into Settings, so callers only ever read Settings.
        return state with
        {
            RecentRepositoryPaths = state.RecentRepositoryPaths ?? Array.Empty<string>(),
            RecentCommands = state.RecentCommands ?? Array.Empty<string>(),
            Settings = AppSettings.From(state),
            Theme = null,
            DiffLayout = null,
            MergeMode = Enum.IsDefined(state.MergeMode) ? state.MergeMode : MergeMode.Default,
            RepositoryGroups = RepairGroups(state.RepositoryGroups),
            Identities = RepairIdentities(state.Identities)
        };
    }

    // A missing list, a null group or a group without paths loads as empty; names and duplicates are left to the preference rules.
    private static IReadOnlyList<RepositoryGroup> RepairGroups(IReadOnlyList<RepositoryGroup>? groups) =>
        groups is null
            ? Array.Empty<RepositoryGroup>()
            : groups
                .Where(group => group is not null)
                .Select(group => group with { Name = group.Name ?? "", Paths = (group.Paths ?? Array.Empty<string>()).Where(path => path is not null).ToArray() })
                .ToArray();

    // A missing list or entry loads as nothing; missing text loads empty, and a route needs a service and an alias or a user.
    private static IReadOnlyList<SavedIdentity> RepairIdentities(IReadOnlyList<SavedIdentity>? identities) =>
        identities is null
            ? Array.Empty<SavedIdentity>()
            : identities
                .Where(identity => identity is not null)
                .Select(identity => new SavedIdentity(identity.Label ?? "", identity.AuthorName ?? "", identity.AuthorEmail ?? "", (identity.Routes ?? Array.Empty<IdentityRoute>())
                    .Where(route => route is not null && !string.IsNullOrWhiteSpace(route.Service) && !(string.IsNullOrWhiteSpace(route.SshHostAlias) && string.IsNullOrWhiteSpace(route.HttpsUserName)))
                    .ToArray()))
                .ToArray();

    public Task SaveAsync(AppState state, CancellationToken cancellationToken = default) =>
        AtomicJsonFile.WriteAsync(_stateFilePath, state, cancellationToken);
}
