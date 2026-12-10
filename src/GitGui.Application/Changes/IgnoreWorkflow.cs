using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Changes;

/// <summary>
/// Adding ignore patterns for untracked files, bound to the session and snapshot revision the user was looking at.
/// </summary>
/// <param name="Paths">The selected files: each must still be listed and untracked.</param>
/// <param name="Lines">The patterns to write, as the dialog showed them.</param>
public sealed record IgnoreRequest(Guid SessionId, int Revision, IReadOnlyList<string> Paths, IReadOnlyList<string> Lines, IgnoreDestination Destination);

public interface IIgnoreWorkflow
{
    /// <summary>The destination's file for the open repository, or null when none is open or Git cannot say.</summary>
    Task<string?> LocateAsync(IgnoreDestination destination, CancellationToken cancellationToken = default);

    Task<OperationOutcome> IgnoreAsync(IgnoreRequest request, CancellationToken cancellationToken = default);
}

public sealed class IgnoreWorkflow : IIgnoreWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IRepositorySessionService _sessions;
    private readonly IGitIgnoreService _ignores;

    public IgnoreWorkflow(MutationRunner runner, IRepositorySessionService sessions, IGitIgnoreService ignores)
    {
        _runner = runner;
        _sessions = sessions;
        _ignores = ignores;
    }

    /// <summary>How outcomes name a destination: ".gitignore", "this clone's exclude file", "your global ignore file".</summary>
    public static string Name(IgnoreDestination destination) => destination switch
    {
        IgnoreDestination.Clone => "this clone's exclude file",
        IgnoreDestination.Global => "your global ignore file",
        _ => ".gitignore"
    };

    public async Task<string?> LocateAsync(IgnoreDestination destination, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return null;
        }

        try
        {
            return await _ignores.LocateAsync(snapshot.Session.Root, destination, snapshot.Session.Executable, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null; // the dialog shows no path; writing reports the failure
        }
    }

    public Task<OperationOutcome> IgnoreAsync(IgnoreRequest request, CancellationToken cancellationToken = default) =>
        _runner.RunAsync(
            new MutationPlan(
                "Ignore",
                request.SessionId,
                request.Revision,
                (snapshot, _) => Task.FromResult(Check(request, snapshot)),
                (snapshot, token) => WriteAsync(request, snapshot, token)),
            cancellationToken);

    /// <summary>Why the request would be refused against <paramref name="snapshot"/>, or null.</summary>
    public static string? Check(IgnoreRequest request, RepositorySnapshot snapshot)
    {
        var lines = request.Lines.Where(line => line.Length > 0).ToArray();
        if (lines.Length == 0 || request.Paths.Count == 0)
        {
            return "Nothing to ignore.";
        }

        if (lines.FirstOrDefault(line => !IgnorePattern.CanWrite(line)) is { } broken)
        {
            return $"'{broken}' cannot be written as one ignore line.";
        }

        foreach (var path in request.Paths)
        {
            var file = snapshot.Find(path);
            if (file is null)
            {
                return $"'{path}' is no longer listed. Review the current changes and try again.";
            }

            if (!file.IsUntracked)
            {
                return $"'{path}' is tracked, so Git would keep showing its changes. Only untracked files can be ignored.";
            }
        }

        return null;
    }

    private async Task<string> WriteAsync(IgnoreRequest request, RepositorySnapshot snapshot, CancellationToken token)
    {
        var lines = request.Lines.Where(line => line.Length > 0).ToArray();
        var session = snapshot.Session;
        var added = await _ignores.AppendAsync(session.Root, request.Destination, lines, session.Executable, token);
        var name = Name(request.Destination);
        return added switch
        {
            0 => $"Already in {name}: nothing added.",
            1 when lines.Length == 1 => $"Added '{lines[0]}' to {name}.",
            1 => $"Added 1 pattern to {name}.",
            _ => $"Added {added} patterns to {name}."
        };
    }
}
