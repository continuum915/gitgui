using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Changes;

public enum ConflictResolution
{
    /// <summary>The working file holds the resolved text: <c>git add</c>.</summary>
    MarkResolved,

    /// <summary>A delete conflict, keeping the file as it is in the working tree: <c>git add</c>.</summary>
    Keep,

    /// <summary>A delete conflict, deleting the file: <c>git rm</c>.</summary>
    Delete
}

/// <summary>Resolve the conflicted file the user was looking at.</summary>
public sealed record ConflictRequest(Guid SessionId, int Revision, string Path, ConflictResolution Resolution);

/// <summary>Which side of a conflict deleted the file, read from the status letters (UD, DU, DD).</summary>
public enum ConflictDeletion
{
    None,
    ByThem,
    ByUs,
    Both
}

public interface IConflictWorkflow
{
    /// <summary>Lines in the open repository's working file that look like leftover conflict markers. A read.</summary>
    Task<IReadOnlyList<int>> FindMarkersAsync(string path, CancellationToken cancellationToken = default);

    Task<OperationOutcome> ResolveAsync(ConflictRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Marks conflicted files resolved, or settles delete conflicts, through the mutation runner.</summary>
public sealed class ConflictWorkflow : IConflictWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitIndexService _index;

    public ConflictWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitIndexService index)
    {
        _runner = runner;
        _sessions = sessions;
        _index = index;
    }

    public static ConflictDeletion Deletion(GitFileStatus file) => (file.IndexState, file.WorkTreeState) switch
    {
        _ when !file.IsUnmerged => ConflictDeletion.None,
        (GitFileState.Deleted, GitFileState.Deleted) => ConflictDeletion.Both,
        (GitFileState.Deleted, _) => ConflictDeletion.ByUs,
        (_, GitFileState.Deleted) => ConflictDeletion.ByThem,
        _ => ConflictDeletion.None
    };

    public Task<IReadOnlyList<int>> FindMarkersAsync(string path, CancellationToken cancellationToken = default) =>
        _sessions.Current is { } snapshot
            ? _index.FindConflictMarkersAsync(snapshot.Session.Root, path, cancellationToken)
            : Task.FromResult<IReadOnlyList<int>>([]);

    public Task<OperationOutcome> ResolveAsync(ConflictRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            request.Resolution == ConflictResolution.MarkResolved ? "Mark resolved" : $"{request.Resolution} file",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Check(request, snapshot)),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                if (request.Resolution == ConflictResolution.Delete)
                {
                    await _index.RemoveAsync(session.Root, [request.Path], session.Executable, token);
                }
                else
                {
                    await _index.StageAsync(session.Root, [request.Path], session.Executable, token);
                }

                return Message(request, snapshot.Status.Files.Count(file => file.IsUnmerged) - 1);
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    private static string? Check(ConflictRequest request, RepositorySnapshot snapshot)
    {
        if (snapshot.Find(request.Path) is not { IsUnmerged: true } file)
        {
            return $"'{request.Path}' is no longer conflicted. Nothing was changed.";
        }

        return request.Resolution == ConflictResolution.Keep && Deletion(file) == ConflictDeletion.Both
            ? $"Both sides deleted '{request.Path}', so there is no version to keep. Delete it instead."
            : null;
    }

    private static string Message(ConflictRequest request, int left)
    {
        var done = request.Resolution switch
        {
            ConflictResolution.Keep => $"Kept '{request.Path}'",
            ConflictResolution.Delete => $"Deleted '{request.Path}'",
            _ => $"Marked '{request.Path}' resolved"
        };
        return done + (left switch
        {
            <= 0 => " · no conflicts left",
            1 => " · 1 conflict left",
            _ => $" · {left} conflicts left"
        });
    }
}
