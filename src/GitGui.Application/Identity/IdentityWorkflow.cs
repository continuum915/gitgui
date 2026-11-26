using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Application.Identity;

/// <summary>
/// A repository identity read: the identity, or why it could not be read. <see cref="IsObsolete"/> when another
/// repository was opened while Git ran; such a result must not be shown.
/// </summary>
public sealed record IdentityResult(RepositoryIdentity? Identity, string? Message = null, string? Details = null)
{
    public bool IsObsolete { get; init; }

    public static IdentityResult Obsolete { get; } = new(Identity: null) { IsObsolete = true };
}

/// <summary>Switch the repository to the plan the dialog showed, read at <paramref name="Revision"/> of <paramref name="SessionId"/>.</summary>
public sealed record SwitchIdentityRequest(Guid SessionId, int Revision, IdentitySwitchPlan Plan);

public interface IIdentityWorkflow
{
    /// <summary>The open repository's session, or null when none is open.</summary>
    Guid? CurrentSession { get; }

    /// <summary>A read: it never takes the operation lock. Cancellation surfaces as OperationCanceledException.</summary>
    Task<IdentityResult> ReadAsync(Guid session, CancellationToken cancellationToken = default);

    /// <summary>Writes the switch under the operation lock; refused while an operation is in progress.</summary>
    Task<OperationOutcome> SwitchAsync(SwitchIdentityRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks the remote whether it accepts this computer's credentials (on request only). A network read under the
    /// operation lock, so the status bar shows it with Cancel; never a write. Busy, cancelled and failed checks come back as
    /// checks that were not accepted.
    /// </summary>
    Task<ConnectionCheck> CheckAsync(Guid session, RemoteIdentity remote, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads who the open repository commits and pushes as. Not tied to a revision:
/// the identity lives in config, which the status snapshot does not track, so a read is only obsolete once another
/// repository is open. A switch is a write: a <see cref="MutationPlan"/> that touches only the repository's own config.
/// </summary>
public sealed class IdentityWorkflow : IIdentityWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IGitIdentityService _identity;
    private readonly MutationRunner _runner;
    private readonly IOperationCoordinator _coordinator;

    public const string SwitchOperation = "Switch identity";

    public IdentityWorkflow(IRepositorySessionService sessions, IGitIdentityService identity, MutationRunner runner, IOperationCoordinator coordinator)
    {
        _sessions = sessions;
        _identity = identity;
        _runner = runner;
        _coordinator = coordinator;
    }

    public Guid? CurrentSession => _sessions.Current?.Session.Id;

    public async Task<IdentityResult> ReadAsync(Guid session, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot || snapshot.Session.Id != session)
        {
            return IdentityResult.Obsolete;
        }

        try
        {
            var identity = await _identity.ReadAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);
            return CurrentSession == session ? new IdentityResult(identity) : IdentityResult.Obsolete;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new IdentityResult(null, exception.Message, (exception as GitCommandException)?.Details);
        }
    }

    public Task<OperationOutcome> SwitchAsync(SwitchIdentityRequest request, CancellationToken cancellationToken = default) =>
        _runner.RunAsync(new MutationPlan(
            SwitchOperation,
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Refusal(snapshot.Status)),
            async (snapshot, token) =>
            {
                await _identity.ApplyAsync(snapshot.Session.Root, request.Plan, snapshot.Session.Executable, token);
                return Done(snapshot.Session.Root, request.Plan);
            }), cancellationToken);

    public async Task<ConnectionCheck> CheckAsync(Guid session, RemoteIdentity remote, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot || snapshot.Session.Id != session)
        {
            return ConnectionCheck.Failed("That repository is no longer open.");
        }

        using var lease = _coordinator.TryBegin($"Checking {remote.Name}", cancellationToken, RemoteTimeouts.Network);
        if (lease is null)
        {
            return ConnectionCheck.Failed("Another operation is running. Check again when it finishes.");
        }

        try
        {
            return await _identity.CheckAsync(snapshot.Session.Root, remote, snapshot.Session.Executable, lease.Token);
        }
        catch (OperationCanceledException)
        {
            return ConnectionCheck.Failed($"The check was {lease.InterruptionReason}.");
        }
        catch (GitCommandException exception)
        {
            return ConnectionCheck.Failed(exception.Message, exception.Details);
        }
    }

    /// <summary>Why the identity cannot be switched now (author changes mid-operation are confusing), or null.</summary>
    public static string? Refusal(GitRepositoryStatus status) => status.InProgressOperation == GitOperationKind.None
        ? null
        : $"{status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before switching identity.";

    /// <summary>The toast: "orders-api-github now commits and pushes as hubot" ("now commits as" when no remote changed).</summary>
    public static string Done(string root, IdentitySwitchPlan plan) => plan.Remotes.Any(remote => remote.IsChanged)
        ? $"{Name(root)} now commits and pushes as {plan.Identity.Label}"
        : $"{Name(root)} now commits as {plan.Identity.Label}";

    /// <summary>The repository's folder name: "orders-api-github" for C:\src\orders-api-github.</summary>
    public static string Name(string root)
    {
        var trimmed = root.TrimEnd('/', '\\');
        return trimmed[(trimmed.LastIndexOfAny(['/', '\\']) + 1)..];
    }
}
