using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Stashes;

/// <summary>Saves the working changes. A blank message keeps Git's "WIP on &lt;branch&gt;".</summary>
public sealed record SaveStashRequest(Guid SessionId, int Revision, string? Message, bool IncludeUntracked);

/// <summary>Restores or drops the stash the user saw: its index AND its commit, so a shifted list changes nothing.</summary>
public sealed record StashRequest(Guid SessionId, int Revision, GitStash Stash);

public interface IStashChangeWorkflow
{
    Task<OperationOutcome> SaveAsync(SaveStashRequest request, CancellationToken cancellationToken = default);

    /// <summary>Applies the stash and removes it (<c>git stash pop</c>). With conflicts, Git keeps it and the outcome warns.</summary>
    Task<OperationOutcome> PopAsync(StashRequest request, CancellationToken cancellationToken = default);

    /// <summary>Applies the stash and keeps it (<c>git stash apply</c>).</summary>
    Task<OperationOutcome> ApplyAsync(StashRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> DropAsync(StashRequest request, CancellationToken cancellationToken = default);
}

public sealed class StashChangeWorkflow : IStashChangeWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitStashService _reader;
    private readonly IGitStashChangeService _writer;

    public StashChangeWorkflow(MutationRunner runner, IGitStashService reader, IGitStashChangeService writer)
    {
        _runner = runner;
        _reader = reader;
        _writer = writer;
    }

    public Task<OperationOutcome> SaveAsync(SaveStashRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            "Stash",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(SaveRefusal(snapshot.Status, request.IncludeUntracked)),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                await _writer.PushAsync(session.Root, request.Message, request.IncludeUntracked, session.Executable, token);
                return SavedMessage(request.IncludeUntracked, snapshot);
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    public Task<OperationOutcome> PopAsync(StashRequest request, CancellationToken cancellationToken = default) =>
        RestoreAsync(request, drop: true, cancellationToken);

    public Task<OperationOutcome> ApplyAsync(StashRequest request, CancellationToken cancellationToken = default) =>
        RestoreAsync(request, drop: false, cancellationToken);

    public Task<OperationOutcome> DropAsync(StashRequest request, CancellationToken cancellationToken = default)
    {
        var stash = request.Stash;
        var plan = new MutationPlan(
            "Drop stash",
            request.SessionId,
            request.Revision,
            (snapshot, token) => CheckSameStashAsync(stash, snapshot, token),
            async (snapshot, token) =>
            {
                await _writer.DropAsync(snapshot.Session.Root, stash.Index, snapshot.Session.Executable, token);
                return $"Dropped '{stash.Message}'. To get it back, run: {RestoreCommand(stash)}";
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>The command that puts a dropped stash back on the list (its commit stays in the object store for a while).</summary>
    public static string RestoreCommand(GitStash stash) => $"git stash store -m \"{stash.Subject.Replace("\"", "\\\"", StringComparison.Ordinal)}\" {stash.Id}";

    private async Task<OperationOutcome> RestoreAsync(StashRequest request, bool drop, CancellationToken cancellationToken)
    {
        var stash = request.Stash;
        var result = GitStashApplyResult.Clean;
        var plan = new MutationPlan(
            drop ? "Restore stash" : "Apply stash",
            request.SessionId,
            request.Revision,
            (snapshot, token) => CheckRestoreAsync(stash, snapshot, token),
            async (snapshot, token) =>
            {
                result = await _writer.ApplyAsync(snapshot.Session.Root, stash.Index, drop, snapshot.Session.Executable, token);
                return result == GitStashApplyResult.Clean
                    ? $"Restored '{stash.Message}' · the stash was {(drop ? "removed" : "kept")}"
                    : $"Restored '{stash.Message}' with conflicts";
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return outcome.IsSuccess && result == GitStashApplyResult.Conflicts
            ? outcome.WithWarnings([drop
                ? "The stash was kept. Resolve the conflicted files in Changes, then drop it."
                : "Resolve the conflicted files in Changes."])
            : outcome;
    }

    /// <summary>Why saving would be refused for <paramref name="status"/>, or null when there is something to stash.</summary>
    public static string? SaveRefusal(GitRepositoryStatus status, bool includeUntracked)
    {
        if (status.Branch.IsUnborn)
        {
            return "This repository has no commits yet. Make a first commit before stashing.";
        }

        if (status.HasConflicts || status.InProgressOperation != GitOperationKind.None)
        {
            return "Resolve the conflicts, or finish the operation in progress, before stashing.";
        }

        return Saved(status, includeUntracked).Count == 0
            ? includeUntracked || !status.Files.Any(file => file.IsUntracked)
                ? "There is nothing to stash."
                : "There is nothing to stash except untracked files. Include untracked files to stash them."
            : null;
    }

    private static string SavedMessage(bool includeUntracked, RepositorySnapshot before)
    {
        var saved = Saved(before.Status, includeUntracked).Count;
        var left = includeUntracked ? 0 : before.Status.Files.Count(file => file.IsUntracked);
        var files = saved == 1 ? "1 file" : $"{saved} files";
        return left == 0
            ? $"Stashed {files} · the working tree is clean"
            : $"Stashed {files} · {(left == 1 ? "1 untracked file was" : $"{left} untracked files were")} left in place";
    }

    private static List<GitFileStatus> Saved(GitRepositoryStatus status, bool includeUntracked) =>
        status.Files.Where(file => file.IsUntracked ? includeUntracked : file.HasStagedChange || file.HasWorkingTreeChange).ToList();

    private async Task<string?> CheckRestoreAsync(GitStash stash, RepositorySnapshot snapshot, CancellationToken token)
    {
        var status = snapshot.Status;
        return status.HasConflicts || status.InProgressOperation != GitOperationKind.None
            ? "Resolve the conflicts, or finish the operation in progress, before restoring a stash. Nothing was changed."
            : await CheckSameStashAsync(stash, snapshot, token);
    }

    private async Task<string?> CheckSameStashAsync(GitStash stash, RepositorySnapshot snapshot, CancellationToken token)
    {
        var stashes = await _reader.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
        return stashes.Any(entry => entry.Index == stash.Index && entry.Id == stash.Id)
            ? null
            : "The stash list changed since you looked at it, so nothing was changed. Look at the list again and retry.";
    }
}
