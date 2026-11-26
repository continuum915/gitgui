using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;
using GitGui.Domain.Identity;

namespace GitGui.Application.Sessions;

public interface IRepositoryOpenWorkflow
{
    /// <summary>Recent repositories as an immutable copy, newest first.</summary>
    IReadOnlyList<string> Recents { get; }

    /// <summary>Repository groups from the same load as <see cref="Recents"/> (state is read once), kept current after each save.</summary>
    IReadOnlyList<RepositoryGroup> Groups { get; }

    /// <summary>Saved identities from the same load.</summary>
    IReadOnlyList<SavedIdentity> Identities { get; }

    /// <summary>Loads preferences and opens the last repository if it still exists. Null when there is nothing to open.</summary>
    Task<OperationOutcome?> StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Opens a repository, then remembers it. A preference warning never undoes a successful open.</summary>
    Task<OperationOutcome> OpenAsync(string candidatePath, CancellationToken cancellationToken = default);
}

public sealed class RepositoryOpenWorkflow : IRepositoryOpenWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IRepositoryPreferencesService _preferences;

    public RepositoryOpenWorkflow(IRepositorySessionService sessions, IRepositoryPreferencesService preferences)
    {
        _sessions = sessions;
        _preferences = preferences;
    }

    public IReadOnlyList<string> Recents { get; private set; } = Array.Empty<string>();

    public IReadOnlyList<RepositoryGroup> Groups { get; private set; } = Array.Empty<RepositoryGroup>();

    public IReadOnlyList<SavedIdentity> Identities { get; private set; } = Array.Empty<SavedIdentity>();

    public async Task<OperationOutcome?> StartAsync(CancellationToken cancellationToken = default)
    {
        var loaded = await _preferences.LoadAsync(cancellationToken);
        Recents = loaded.RecentRepositories;
        Groups = loaded.RepositoryGroups;
        Identities = loaded.Identities;

        if (string.IsNullOrWhiteSpace(loaded.CurrentRepositoryPath))
        {
            return loaded.Warning is null
                ? null
                : OperationOutcome.Rejected("Load preferences", "Open a repository to begin.").WithWarnings([loaded.Warning]);
        }

        var outcome = await OpenAsync(loaded.CurrentRepositoryPath, cancellationToken);
        return loaded.Warning is null ? outcome : outcome.WithWarnings([loaded.Warning]);
    }

    public async Task<OperationOutcome> OpenAsync(string candidatePath, CancellationToken cancellationToken = default)
    {
        var outcome = await _sessions.OpenAsync(candidatePath, cancellationToken);
        if (!outcome.IsSuccess || outcome.Snapshot is null)
        {
            return outcome;
        }

        // Publication has already happened; saving preferences can only add a warning.
        var saved = await _preferences.RecordSelectionAsync(outcome.Snapshot.Session.Root, cancellationToken);
        Recents = saved.RecentRepositories;
        Groups = saved.RepositoryGroups;
        return saved.Warning is null ? outcome : outcome.WithWarnings([saved.Warning]);
    }
}
