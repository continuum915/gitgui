using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Changes;

/// <summary>
/// Write a conflicted file from the editor. <see cref="Text"/> is the whole
/// file; <see cref="Working"/> is what the editor read, for the stale check. <see cref="Stage"/> also runs <c>git add</c>
/// (Mark resolved); <see cref="Overwrite"/> writes even when the file changed on disk since it was read.
/// </summary>
public sealed record ConflictWriteRequest(Guid SessionId, int Revision, string Path, string Text, ConflictWorkingFile Working)
{
    public bool Stage { get; init; }

    public bool Overwrite { get; init; }
}

/// <summary>Take a whole side of a conflicted file and stage it.</summary>
public sealed record ConflictSideRequest(Guid SessionId, int Revision, string Path, ConflictSide Side, string SideName);

/// <summary>
/// Take one whole side of every listed conflicted file and stage them: the files the user saw as both changed. A file
/// one side deleted is never in <paramref name="Paths"/> (there is no such side to take).
/// </summary>
public sealed record ConflictSideAllRequest(Guid SessionId, int Revision, IReadOnlyList<string> Paths, ConflictSide Side, string SideName);

/// <summary>The outcome, and whether nothing was written because the file changed on disk since the editor read it.</summary>
public sealed record ConflictWriteOutcome(OperationOutcome Outcome, bool ChangedOnDisk);

public interface IConflictEditorWorkflow
{
    /// <summary>Reads a conflicted file of the open repository for the editor; null when no repository is open. A read: no operation lock.</summary>
    Task<ConflictFile?> ReadAsync(string path, CancellationToken cancellationToken = default);

    Task<ConflictWriteOutcome> WriteAsync(ConflictWriteRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> TakeSideAsync(ConflictSideRequest request, CancellationToken cancellationToken = default);

    Task<OperationOutcome> TakeSideForAllAsync(ConflictSideAllRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Reads conflicted files and writes the editor's result through the mutation runner.</summary>
public sealed class ConflictEditorWorkflow : IConflictEditorWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitConflictService _conflicts;
    private readonly IGitIndexService _index;

    public ConflictEditorWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitConflictService conflicts, IGitIndexService index)
    {
        _runner = runner;
        _sessions = sessions;
        _conflicts = conflicts;
        _index = index;
    }

    public async Task<ConflictFile?> ReadAsync(string path, CancellationToken cancellationToken = default) =>
        _sessions.Current is { } snapshot
            ? await _conflicts.ReadAsync(snapshot.Session.Root, path, snapshot.Session.Executable, cancellationToken)
            : null;

    public async Task<ConflictWriteOutcome> WriteAsync(ConflictWriteRequest request, CancellationToken cancellationToken = default)
    {
        var changed = false;
        var plan = new MutationPlan(
            request.Stage ? "Mark resolved" : "Save file",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Check(request.Path, snapshot)),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                var working = request.Working;
                var written = await _conflicts.WriteAsync(session.Root, request.Path, request.Text, working.Encoding, working.Hash, request.Overwrite, token);
                if (written == ConflictWriteResult.ChangedOnDisk)
                {
                    changed = true;
                    throw new GitCommandException($"'{request.Path}' changed outside the app since you opened it. Nothing was written.", new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
                }

                if (!request.Stage)
                {
                    return $"Saved '{request.Path}' · not marked resolved yet";
                }

                await _index.StageAsync(session.Root, [request.Path], session.Executable, token);
                return Resolved(request.Path, snapshot);
            });

        var outcome = await _runner.RunAsync(plan, cancellationToken);
        return new ConflictWriteOutcome(outcome, changed);
    }

    public Task<OperationOutcome> TakeSideAsync(ConflictSideRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            $"Use {request.SideName}",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Check(request.Path, snapshot)),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                await _conflicts.TakeSideAsync(session.Root, request.Path, request.Side, session.Executable, token);
                await _index.StageAsync(session.Root, [request.Path], session.Executable, token);
                return Resolved(request.Path, snapshot);
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>Conflicted files whose both sides still exist, so a whole side can be taken (not a delete conflict).</summary>
    public static IReadOnlyList<string> SideTakeable(GitRepositoryStatus status) =>
        status.Files.Where(file => file.IsUnmerged && ConflictWorkflow.Deletion(file) == ConflictDeletion.None).Select(file => file.Path).ToArray();

    public Task<OperationOutcome> TakeSideForAllAsync(ConflictSideAllRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            $"Use {request.SideName} in all files",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(CheckAll(request, snapshot)),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                foreach (var path in request.Paths)
                {
                    await _conflicts.TakeSideAsync(session.Root, path, request.Side, session.Executable, token);
                }

                await _index.StageAsync(session.Root, request.Paths, session.Executable, token);
                var left = snapshot.Status.Files.Count(file => file.IsUnmerged) - request.Paths.Count;
                var files = request.Paths.Count == 1 ? "1 file" : $"{request.Paths.Count} files";
                return $"Used {request.SideName} in {files}" + (left switch
                {
                    <= 0 => " · no conflicts left",
                    1 => " · 1 conflict left (a deleted file)",
                    _ => $" · {left} conflicts left (deleted files)"
                });
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    private static string? CheckAll(ConflictSideAllRequest request, RepositorySnapshot snapshot)
    {
        if (request.Paths.Count == 0)
        {
            return "There are no conflicted files to resolve this way. Nothing was changed.";
        }

        var takeable = SideTakeable(snapshot.Status).ToHashSet(StringComparer.Ordinal);
        return request.Paths.All(takeable.Contains)
            ? null
            : "The conflicted files changed since you chose. Nothing was changed; choose again.";
    }

    private static string? Check(string path, RepositorySnapshot snapshot) =>
        snapshot.Find(path) is { IsUnmerged: true } ? null : $"'{path}' is no longer conflicted. Nothing was changed.";

    private static string Resolved(string path, RepositorySnapshot snapshot) =>
        $"Resolved '{path}'" + ((snapshot.Status.Files.Count(file => file.IsUnmerged) - 1) switch
        {
            <= 0 => " · no conflicts left",
            1 => " · 1 conflict left",
            var left => $" · {left} conflicts left"
        });
}
