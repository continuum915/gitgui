using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Changes;

/// <summary>A discard bound to the session and snapshot revision the user confirmed against.</summary>
public sealed record DiscardRequest(Guid SessionId, int Revision, string Path);

public interface IDiscardWorkflow
{
    Task<OperationOutcome> DiscardAsync(DiscardRequest request, CancellationToken cancellationToken = default);
}

public sealed class DiscardWorkflow : IDiscardWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitDiscardService _discard;

    public DiscardWorkflow(MutationRunner runner, IGitDiscardService discard)
    {
        _runner = runner;
        _discard = discard;
    }

    /// <summary>Whether a file can be discarded: tracked, changed on disk, not in conflict.</summary>
    public static bool CanDiscard(GitFileStatus file) =>
        !file.IsUnmerged && file.WorkTreeState is GitFileState.Modified or GitFileState.Deleted;

    public Task<OperationOutcome> DiscardAsync(DiscardRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            "Discard changes",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Check(request, snapshot)),
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                var backup = await _discard.DiscardAsync(session.Root, [request.Path], session.Executable, token);
                return $"Discarded unstaged changes to {request.Path}. To get them back: git stash apply {backup}";
            });

        return _runner.RunAsync(plan, cancellationToken);
    }

    private static string? Check(DiscardRequest request, RepositorySnapshot snapshot) =>
        snapshot.Find(request.Path) switch
        {
            null => $"'{request.Path}' is no longer listed. Review the current changes and try again.",
            { IsUnmerged: true } => $"'{request.Path}' has merge conflicts. Resolve them in your merge tool first.",
            var file when !CanDiscard(file) => $"'{request.Path}' has no tracked changes to discard.",
            _ => null
        };
}
