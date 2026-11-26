using GitGui.Application.Abstractions;
using GitGui.Application.Sessions;
using GitGui.Domain.App;

namespace GitGui.Application.Preferences;

/// <summary>
/// The groups after a call. <see cref="Warning"/> says why nothing changed: a refused name or limit (<see cref="Refused"/>), or a save
/// that failed (the groups stay as they were).
/// </summary>
public sealed record RepositoryGroupResult(IReadOnlyList<RepositoryGroup> Groups, string? Warning = null)
{
    public bool Refused { get; init; }

    public bool Changed => Warning is null;
}

public interface IRepositoryGroupsWorkflow
{
    /// <summary>The saved groups, sorted by name. Until the first change these are the ones the start-up load read.</summary>
    IReadOnlyList<RepositoryGroup> Groups { get; }

    /// <summary>The member's folder no longer exists. It stays in its group until removed.</summary>
    bool IsMissing(string path);

    /// <summary>Adds the clone at <paramref name="path"/> to a group, moving it out of any other.</summary>
    Task<RepositoryGroupResult> AddAsync(string group, string path, CancellationToken cancellationToken = default);

    Task<RepositoryGroupResult> RemoveAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Creates a group, with <paramref name="path"/> in it when given.</summary>
    Task<RepositoryGroupResult> CreateAsync(string name, string? path, CancellationToken cancellationToken = default);

    Task<RepositoryGroupResult> RenameAsync(string group, string newName, CancellationToken cancellationToken = default);

    Task<RepositoryGroupResult> DeleteAsync(string group, CancellationToken cancellationToken = default);

    Task<RepositoryGroupResult> SetCollapsedAsync(string group, bool collapsed, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads and changes repository groups. Groups are preferences, not repository
/// writes: no Git, no operation lock. The caller passes the clone (main worktree) path; this stores what it is given. Changes run
/// one at a time so two quick clicks never lose one another.
/// </summary>
public sealed class RepositoryGroupsWorkflow : IRepositoryGroupsWorkflow
{
    private readonly IRepositoryOpenWorkflow _open;
    private readonly IRepositoryPreferencesService _preferences;
    private readonly IGitRepositoryLocator _locator;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<RepositoryGroup>? _saved;

    public RepositoryGroupsWorkflow(IRepositoryOpenWorkflow open, IRepositoryPreferencesService preferences, IGitRepositoryLocator locator)
    {
        _open = open;
        _preferences = preferences;
        _locator = locator;
    }

    public IReadOnlyList<RepositoryGroup> Groups => _saved ?? _open.Groups;

    public bool IsMissing(string path) => !_locator.CandidateDirectoryExists(path);

    public Task<RepositoryGroupResult> AddAsync(string group, string path, CancellationToken cancellationToken = default) =>
        ApplyAsync(groups => RepositoryGroupList.Add(groups, group, path), cancellationToken);

    public Task<RepositoryGroupResult> RemoveAsync(string path, CancellationToken cancellationToken = default) =>
        ApplyAsync(groups => RepositoryGroupList.Remove(groups, path), cancellationToken);

    public Task<RepositoryGroupResult> CreateAsync(string name, string? path, CancellationToken cancellationToken = default) =>
        ApplyAsync(groups => RepositoryGroupList.Create(groups, name, path), cancellationToken);

    public Task<RepositoryGroupResult> RenameAsync(string group, string newName, CancellationToken cancellationToken = default) =>
        ApplyAsync(groups => RepositoryGroupList.Rename(groups, group, newName), cancellationToken);

    public Task<RepositoryGroupResult> DeleteAsync(string group, CancellationToken cancellationToken = default) =>
        ApplyAsync(groups => RepositoryGroupList.Delete(groups, group), cancellationToken);

    public Task<RepositoryGroupResult> SetCollapsedAsync(string group, bool collapsed, CancellationToken cancellationToken = default) =>
        ApplyAsync(groups => RepositoryGroupList.SetCollapsed(groups, group, collapsed), cancellationToken);

    private async Task<RepositoryGroupResult> ApplyAsync(Func<IReadOnlyList<RepositoryGroup>, RepositoryGroupChange> rule, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var change = rule(Groups);
            if (change.IsRefused)
            {
                return new RepositoryGroupResult(Groups, change.Refusal) { Refused = true };
            }

            // The preferences service keeps its previous groups when the save fails, so these stay as they were too.
            var saved = await _preferences.SetRepositoryGroupsAsync(change.Groups, cancellationToken);
            if (saved.Warning is null)
            {
                _saved = saved.RepositoryGroups;
            }

            return new RepositoryGroupResult(Groups, saved.Warning);
        }
        finally
        {
            _gate.Release();
        }
    }
}
