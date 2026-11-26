using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Domain.Git;

namespace GitGui.Application.Sessions;

/// <summary>Clone <paramref name="Url"/> into the folder <paramref name="FolderName"/> inside <paramref name="Location"/>.</summary>
public sealed record CloneRequest(string Url, string Location, string FolderName);

/// <summary>Create an empty repository in the folder <paramref name="FolderName"/> inside <paramref name="Location"/>.</summary>
public sealed record NewRepositoryRequest(string Location, string FolderName, string InitialBranch = "main");

public interface IRepositoryCreateWorkflow
{
    /// <summary>Where a repository with this location and folder name would go, and whether it can go there.</summary>
    CreateTarget InspectTarget(string location, string folderName);

    /// <summary>Clones under the operation lock with no time limit (Cancel stops it), then opens the clone.</summary>
    Task<OperationOutcome> CloneAsync(CloneRequest request, IProgress<GitProgress>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Runs <c>git init</c> under the operation lock, then opens the new repository.</summary>
    Task<OperationOutcome> InitAsync(NewRepositoryRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Clone and New repository. There is no session yet, so this is not a <see cref="MutationPlan"/>: it takes the window's
/// operation lock itself (same busy state and Cancel as every other write), releases it, and hands the new folder to
/// <see cref="IRepositoryOpenWorkflow"/>, which opens it and records it in the recent list.
/// </summary>
public sealed class RepositoryCreateWorkflow : IRepositoryCreateWorkflow
{
    public const string CloneOperation = "Clone";
    public const string NewOperation = "New repository";

    private readonly IOperationCoordinator _coordinator;
    private readonly IGitRepositoryCreateService _creator;
    private readonly IGitInstallationService _installation;
    private readonly IRepositoryOpenWorkflow _open;

    public RepositoryCreateWorkflow(IOperationCoordinator coordinator, IGitRepositoryCreateService creator, IGitInstallationService installation, IRepositoryOpenWorkflow open)
    {
        _coordinator = coordinator;
        _creator = creator;
        _installation = installation;
        _open = open;
    }

    public CreateTarget InspectTarget(string location, string folderName) => _creator.InspectTarget(location, folderName);

    public async Task<OperationOutcome> CloneAsync(CloneRequest request, IProgress<GitProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var name = request.FolderName.Trim();
        GitCloneResult? clone = null;
        var failure = await RunLockedAsync(CloneOperation, $"Cloning {name}", Timeout.InfiniteTimeSpan, request.Location, name, async (path, executable, token) =>
            clone = await _creator.CloneAsync(request.Url.Trim(), path, progress, executable, token), cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        var opened = await _open.OpenAsync(clone!.Path, cancellationToken);
        if (!opened.IsSuccess)
        {
            return OperationOutcome.Failed(CloneOperation, $"Cloned {name} to {clone.Path}, but it could not be opened: {opened.Message}", opened.Details, opened.Snapshot, writeCompleted: true);
        }

        var branch = opened.Snapshot?.Status.Branch.Head is { Length: > 0 } head ? $" · on {head}" : string.Empty;
        var submodules = clone.UsesSubmodules ? " This repository uses submodules; run git submodule update --init in a terminal." : string.Empty;
        return OperationOutcome.Succeeded(CloneOperation, $"Cloned {name}{branch}{submodules}", opened.Snapshot).WithWarnings(opened.WarningList);
    }

    public async Task<OperationOutcome> InitAsync(NewRepositoryRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.FolderName.Trim();
        string? created = null;
        var failure = await RunLockedAsync(NewOperation, $"Creating {name}", null, request.Location, name, async (path, executable, token) =>
        {
            await _creator.InitAsync(path, request.InitialBranch, executable, token);
            created = path;
        }, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        var opened = await _open.OpenAsync(created!, cancellationToken);
        return opened.IsSuccess
            ? OperationOutcome.Succeeded(NewOperation, $"Created {name} · make a first commit", opened.Snapshot).WithWarnings(opened.WarningList)
            : OperationOutcome.Failed(NewOperation, $"Created {name} at {created}, but it could not be opened: {opened.Message}", opened.Details, opened.Snapshot, writeCompleted: true);
    }

    /// <summary>Runs <paramref name="run"/> holding the lock. Null when it succeeded; otherwise the outcome to show. The lock is released before opening.</summary>
    private async Task<OperationOutcome?> RunLockedAsync(
        string operation,
        string busyText,
        TimeSpan? timeout,
        string location,
        string name,
        Func<string, GitExecutableInfo, CancellationToken, Task> run,
        CancellationToken cancellationToken)
    {
        using var lease = _coordinator.TryBegin(busyText, cancellationToken, timeout);
        if (lease is null)
        {
            return OperationOutcome.Busy(operation);
        }

        try
        {
            var target = _creator.InspectTarget(location, name);
            if (!target.IsUsable)
            {
                return OperationOutcome.Rejected(operation, target.Problem!);
            }

            var executable = await _installation.ResolveAsync(new GitInstallationRequest(), lease.Token);
            await run(target.Path, executable, lease.Token);
            return null;
        }
        catch (OperationCanceledException)
        {
            return OperationOutcome.Cancelled(operation, $"{busyText} was {lease.InterruptionReason}. Nothing was left on disk.");
        }
        catch (GitCommandException exception)
        {
            return exception.IsRefusal
                ? OperationOutcome.Rejected(operation, exception.Message) with { Details = NullIfEmpty(exception.Details) }
                : OperationOutcome.Failed(operation, exception.Message, NullIfEmpty(exception.Details));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return OperationOutcome.Failed(operation, exception.Message);
        }
    }

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
