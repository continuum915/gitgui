using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.Application.Remote;

public interface IFetchWorkflow
{
    Task<OperationOutcome> FetchAsync(RemoteActionRequest request, CancellationToken cancellationToken = default);
}

public sealed class FetchWorkflow : IFetchWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitRemoteService _remotes;

    public FetchWorkflow(MutationRunner runner, IGitRemoteService remotes)
    {
        _runner = runner;
        _remotes = remotes;
    }

    public Task<OperationOutcome> FetchAsync(RemoteActionRequest request, CancellationToken cancellationToken = default)
    {
        var progress = new RemoteProgressTracker(request.Progress);
        var plan = new MutationPlan("Fetch", request.SessionId, request.Revision, CheckAsync, (snapshot, token) => WriteAsync(snapshot, progress, token))
        {
            Timeout = RemoteTimeouts.Network,
            Interrupted = RemoteCancels.Fetch,
            ReReadAfterInterrupt = true
        };

        return _runner.RunAsync(plan, cancellationToken);
    }

    private async Task<string?> CheckAsync(RepositorySnapshot snapshot, CancellationToken token)
    {
        var remotes = await _remotes.ListRemotesAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
        return remotes.Count == 0
            ? "This repository has no remote. Add one in a terminal (git remote add origin <url>), then fetch."
            : null;
    }

    private async Task<string> WriteAsync(RepositorySnapshot snapshot, RemoteProgressTracker progress, CancellationToken token)
    {
        var updated = await _remotes.FetchAsync(snapshot.Session.Root, progress, snapshot.Session.Executable, token);
        var remotes = await _remotes.ListRemotesAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
        var remote = RemoteText.RemoteOf(snapshot.Status.Branch, remotes);
        return updated == 0
            ? $"Fetched {remote} · no new commits"
            : $"Fetched {remote} · {RemoteText.Count(updated, "branch", "branches")} updated";
    }
}
