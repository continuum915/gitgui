using GitGui.Application.Abstractions;
using GitGui.Application.Logging;
using GitGui.Application.Operations;
using GitGui.Domain.Git;

namespace GitGui.Application.Sessions;

public sealed class RepositorySessionService : IRepositorySessionService
{
    private const string OpenOperation = "Open repository";
    private const string RefreshOperation = "Refresh status";

    private readonly IOperationCoordinator _coordinator;
    private readonly IGitInstallationService _installation;
    private readonly IGitRepositoryLocator _locator;
    private readonly IGitRepositoryStatusService _statusService;
    private readonly SnapshotStore _store = new();
    private readonly IAppLog _log;
    private GitExecutableInfo? _executable;

    public RepositorySessionService(
        IOperationCoordinator coordinator,
        IGitInstallationService installation,
        IGitRepositoryLocator locator,
        IGitRepositoryStatusService statusService,
        IAppLog? log = null)
    {
        _coordinator = coordinator;
        _installation = installation;
        _locator = locator;
        _statusService = statusService;
        _log = log ?? NullAppLog.Instance;
    }

    public event EventHandler<RepositorySnapshot?>? SnapshotChanged
    {
        add => _store.Changed += value;
        remove => _store.Changed -= value;
    }

    public RepositorySnapshot? Current => _store.Current;

    public async Task<GitAvailability> CheckGitAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var executable = _executable ??= await ResolveExecutableAsync(cancellationToken);
            return GitVersion.WarningFor(executable.Version) is { } warning
                ? new GitAvailability(GitAvailabilityKind.TooOld, warning, $"{executable.ExecutablePath} reports version {executable.Version}.")
                : GitAvailability.Ready;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _log.LogFailure("Find Git", exception);
            return new GitAvailability(
                GitAvailabilityKind.Missing,
                $"Git was not found. Install Git {GitVersion.Minimum} or newer, then choose Check again.",
                exception.Message);
        }
    }

    public async Task<OperationOutcome> OpenAsync(string candidatePath, CancellationToken cancellationToken = default)
    {
        var outcome = await OpenCoreAsync(candidatePath, cancellationToken);
        _log.LogOutcome(outcome);
        return outcome;
    }

    private async Task<OperationOutcome> OpenCoreAsync(string candidatePath, CancellationToken cancellationToken)
    {
        using var lease = _coordinator.TryBegin(OpenOperation, cancellationToken);
        if (lease is null)
        {
            return OperationOutcome.Busy(OpenOperation);
        }

        try
        {
            // One executable is resolved once and reused for locating, reading, and every later action.
            var executable = _executable ??= await ResolveExecutableAsync(lease.Token);
            var root = await _locator.ResolveRepositoryRootAsync(candidatePath, executable, lease.Token);
            var status = await _statusService.GetStatusAsync(root, executable, lease.Token);

            // Shutdown cancels the lease token; a result that arrives after it must not be published.
            lease.Token.ThrowIfCancellationRequested();
            var snapshot = _store.PublishNew(new RepositorySession(Guid.NewGuid(), root, executable), status);
            return snapshot is null
                ? OperationOutcome.Rejected(OpenOperation, "The window is closing.")
                : OperationOutcome.Succeeded(OpenOperation, OpenedMessage(root, executable), snapshot);
        }
        catch (OperationCanceledException)
        {
            return OperationOutcome.Cancelled(OpenOperation, $"Opening '{candidatePath}' was {lease.InterruptionReason}.{Retained()}", Current);
        }
        catch (Exception exception)
        {
            _log.LogFailure(OpenOperation, exception);
            return OperationOutcome.Failed(
                OpenOperation,
                $"Could not open '{candidatePath}': {exception.Message}{Retained()}",
                DetailsOf(exception),
                Current);
        }
    }

    public async Task<OperationOutcome> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var outcome = await RefreshCoreAsync(cancellationToken);
        _log.LogOutcome(outcome);
        return outcome;
    }

    private async Task<OperationOutcome> RefreshCoreAsync(CancellationToken cancellationToken)
    {
        using var lease = _coordinator.TryBegin(RefreshOperation, cancellationToken);
        return lease is null
            ? OperationOutcome.Busy(RefreshOperation)
            : await RefreshAsync(lease, cancellationToken);
    }

    public Task<OperationOutcome> RefreshAsync(OperationLease lease, CancellationToken cancellationToken = default) =>
        ReadStatusAsync(lease, lease.Token, cancellationToken);

    // The lease was cancelled, so only the caller's token (a fresh time limit) may stop this read.
    public Task<OperationOutcome> RefreshAfterInterruptAsync(OperationLease lease, CancellationToken cancellationToken) =>
        ReadStatusAsync(lease, CancellationToken.None, cancellationToken);

    private async Task<OperationOutcome> ReadStatusAsync(OperationLease lease, CancellationToken leaseToken, CancellationToken cancellationToken)
    {
        // The target is always the validated session, never any editable input.
        var current = _store.Current;
        if (current is null)
        {
            return OperationOutcome.Rejected(RefreshOperation, "Open a repository first.");
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(leaseToken, cancellationToken);
            var status = await _statusService.GetStatusAsync(
                current.Session.Root, current.Session.Executable, linked.Token);

            linked.Token.ThrowIfCancellationRequested();
            var published = _store.PublishRefresh(current.Session.Id, status);
            return published is null
                ? OperationOutcome.Rejected(RefreshOperation, "The repository changed while status was loading; discarded the outdated result.", Current)
                : OperationOutcome.Succeeded(RefreshOperation, "Status is up to date.", published);
        }
        catch (OperationCanceledException)
        {
            return OperationOutcome.Cancelled(RefreshOperation, $"Refresh was {lease.InterruptionReason}; the displayed status may be outdated.", Stale());
        }
        catch (Exception exception)
        {
            _log.LogFailure(RefreshOperation, exception);
            return OperationOutcome.Failed(
                RefreshOperation,
                $"Could not refresh status: {exception.Message} The last known status is shown and marked outdated.",
                DetailsOf(exception),
                Stale());
        }
    }

    private static string OpenedMessage(string root, GitExecutableInfo executable) =>
        GitVersion.WarningFor(executable.Version) is { } warning ? $"Opened {root}. {warning}" : $"Opened {root}.";

    private async Task<GitExecutableInfo> ResolveExecutableAsync(CancellationToken token)
    {
        var executable = await _installation.ResolveAsync(new GitInstallationRequest(), token);
        _log.Write(AppLogLevel.Info, $"Using Git {executable.Version} ({executable.SourceKind}).");
        return executable;
    }

    public void MarkStale() => Stale();

    public void Close() => _store.Close();

    // Once the window is closing nothing may be published, not even a staleness marker.
    private RepositorySnapshot? Stale() => _coordinator.IsShutDown ? _store.Current : _store.MarkStale();

    private string Retained() =>
        _store.Current is { } active ? $" Still showing {active.Session.Root}." : string.Empty;

    private static string? DetailsOf(Exception exception) =>
        exception is GitCommandException git ? git.Details : null;
}
