using GitGui.Application.Abstractions;
using GitGui.Application.Preferences;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Application.Identity;

/// <summary>
/// The saved identities after a call. <see cref="Warning"/> says why nothing changed: a refused identity
/// (<see cref="Refused"/>: the form should show it), or a save that failed (the list stays as it was).
/// </summary>
public sealed record SavedIdentitiesResult(IReadOnlyList<SavedIdentity> Identities, string? Warning = null)
{
    public bool Refused { get; init; }

    public bool Changed => Warning is null;
}

public interface ISavedIdentitiesWorkflow
{
    /// <summary>The saved identities in the user's order. Until the first change these are the ones the start-up load read.</summary>
    IReadOnlyList<SavedIdentity> Identities { get; }

    /// <summary>Raised after a change is saved, on the thread that saved it.</summary>
    event EventHandler? Changed;

    /// <summary>Adds <paramref name="identity"/>, or replaces <paramref name="replacing"/> with it, after checking it.</summary>
    Task<SavedIdentitiesResult> SaveAsync(SavedIdentity? replacing, SavedIdentity identity, CancellationToken cancellationToken = default);

    /// <summary>Forgets an identity. No repository changes.</summary>
    Task<SavedIdentitiesResult> RemoveAsync(SavedIdentity identity, CancellationToken cancellationToken = default);

    /// <summary>Identities the user could save, from <c>~/.ssh/config</c> and the recent repositories (reads only, nothing saved).</summary>
    Task<IReadOnlyList<SavedIdentity>> DetectAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Saved identities. They are preferences, not repository writes:
/// no operation lock, and removing one never changes a repository. Changes run one at a time.
/// </summary>
public sealed class SavedIdentitiesWorkflow : ISavedIdentitiesWorkflow
{
    private readonly IRepositoryOpenWorkflow _open;
    private readonly IRepositoryPreferencesService _preferences;
    private readonly IGitIdentityService _git;
    private readonly ISshConfigReader _sshConfig;
    private readonly IGitInstallationService _installation;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<SavedIdentity>? _saved;

    public SavedIdentitiesWorkflow(IRepositoryOpenWorkflow open, IRepositoryPreferencesService preferences, IGitIdentityService git, ISshConfigReader sshConfig, IGitInstallationService installation)
    {
        _open = open;
        _preferences = preferences;
        _git = git;
        _sshConfig = sshConfig;
        _installation = installation;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<SavedIdentity> Identities => _saved ?? _open.Identities;

    public async Task<SavedIdentitiesResult> SaveAsync(SavedIdentity? replacing, SavedIdentity identity, CancellationToken cancellationToken = default)
    {
        var clean = SavedIdentityRules.Normalize(identity);
        var others = Identities.Where(item => !ReferenceEquals(item, replacing)).ToArray();
        var problem = SavedIdentityRules.Problem(clean, others) ?? await AliasProblemAsync(clean, cancellationToken);
        if (problem is not null)
        {
            return new SavedIdentitiesResult(Identities, problem) { Refused = true };
        }

        var index = Identities.ToList().FindIndex(item => ReferenceEquals(item, replacing));
        return await ApplyAsync(list => index < 0 ? [.. list, clean] : [.. list.Take(index), clean, .. list.Skip(index + 1)], cancellationToken);
    }

    public Task<SavedIdentitiesResult> RemoveAsync(SavedIdentity identity, CancellationToken cancellationToken = default) =>
        ApplyAsync(list => [.. list.Where(item => !ReferenceEquals(item, identity))], cancellationToken);

    public async Task<IReadOnlyList<SavedIdentity>> DetectAsync(CancellationToken cancellationToken = default)
    {
        var hosts = _sshConfig.ReadHosts().Where(host => host.IdentityFiles.Count > 0).ToArray();
        if (hosts.Length == 0)
        {
            return [];
        }

        var executable = await _installation.ResolveAsync(new GitInstallationRequest(), cancellationToken);
        var detected = new List<DetectedHost>();
        foreach (var host in hosts)
        {
            var lookup = await _git.ResolveHostAsync(host.Alias, null, executable, cancellationToken);
            detected.Add(new DetectedHost(host.Alias, lookup.Resolution?.HostName ?? host.Alias, host.IdentityFiles));
        }

        var repositories = new List<RepositoryIdentity>();
        foreach (var path in _open.Recents)
        {
            repositories.AddRange(await ReadOrNoneAsync(path, executable, cancellationToken));
        }

        var saved = Identities;
        return [.. IdentityDetection.Suggest(detected, repositories)
            .Where(suggestion => !saved.Any(item => string.Equals(item.Label, suggestion.Label, StringComparison.OrdinalIgnoreCase)))];
    }

    // A recent repository that cannot be read (moved, not a repository any more) just contributes nothing.
    private async Task<RepositoryIdentity[]> ReadOrNoneAsync(string path, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        try
        {
            return [await _git.ReadAsync(path, executable, cancellationToken)];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }

    // An alias must be one the ssh Git uses can resolve (it must resolve with ssh -G).
    private async Task<string?> AliasProblemAsync(SavedIdentity identity, CancellationToken cancellationToken)
    {
        var aliases = identity.Routes.Select(route => route.SshHostAlias).OfType<string>().Where(alias => alias.Length > 0).ToArray();
        if (aliases.Length == 0)
        {
            return null;
        }

        var executable = await _installation.ResolveAsync(new GitInstallationRequest(), cancellationToken);
        foreach (var alias in aliases)
        {
            var lookup = await _git.ResolveHostAsync(alias, null, executable, cancellationToken);
            if (lookup.Resolution is null)
            {
                return $"ssh could not resolve the host alias {alias}: {lookup.Problem ?? "no reason given"}";
            }
        }

        return null;
    }

    private async Task<SavedIdentitiesResult> ApplyAsync(Func<IReadOnlyList<SavedIdentity>, IReadOnlyList<SavedIdentity>> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            // The preferences service keeps its previous list when the save fails, so this stays as it was too.
            var saved = await _preferences.SetIdentitiesAsync(change(Identities), cancellationToken);
            if (saved.Warning is not null)
            {
                return new SavedIdentitiesResult(Identities, saved.Warning);
            }

            _saved = saved.Identities;
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return new SavedIdentitiesResult(Identities);
    }
}
