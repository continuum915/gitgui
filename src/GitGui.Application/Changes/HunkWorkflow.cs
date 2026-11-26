using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Changes;

/// <summary>One hunk of a file in the snapshot the user reviewed.</summary>
public sealed record HunkRequest(Guid SessionId, int Revision, GitHunkRequest Hunk);

public interface IHunkWorkflow
{
    Task<OperationOutcome> ApplyAsync(HunkRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Stages, unstages or discards one hunk through <see cref="MutationRunner"/>. A discard saves a backup stash first
/// (the same one Discard file makes); no backup means nothing is discarded.
/// </summary>
public sealed class HunkWorkflow : IHunkWorkflow
{
    public const string ChangedMessage = "The file changed; the diff has been refreshed.";

    private readonly MutationRunner _runner;
    private readonly IGitHunkService _hunks;
    private readonly IGitDiscardService _backups;

    public HunkWorkflow(MutationRunner runner, IGitHunkService hunks, IGitDiscardService backups)
    {
        _runner = runner;
        _hunks = hunks;
        _backups = backups;
    }

    public Task<OperationOutcome> ApplyAsync(HunkRequest request, CancellationToken cancellationToken = default)
    {
        var plan = new MutationPlan(
            $"{request.Hunk.Action} hunk",
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Check(request.Hunk, snapshot)),
            (snapshot, token) => WriteAsync(request.Hunk, snapshot, token));

        return _runner.RunAsync(plan, cancellationToken);
    }

    private static string? Check(GitHunkRequest hunk, RepositorySnapshot snapshot)
    {
        var file = snapshot.Find(hunk.Path);
        return hunk.Action switch
        {
            _ when file is null => $"'{hunk.Path}' is no longer listed. Review the current changes and try again.",
            _ when file.IsUnmerged => $"'{hunk.Path}' has merge conflicts. Resolve them in your merge tool first.",
            HunkAction.Stage when !file.HasWorkingTreeChange || file.IsUntracked => $"'{hunk.Path}' has no unstaged hunks.",
            HunkAction.Discard when file.WorkTreeState != GitFileState.Modified => $"'{hunk.Path}' has no unstaged hunks to discard.",
            HunkAction.Unstage when !file.HasStagedChange => $"'{hunk.Path}' has no staged hunks.",
            _ => null
        };
    }

    private async Task<string> WriteAsync(GitHunkRequest hunk, RepositorySnapshot snapshot, CancellationToken token)
    {
        var session = snapshot.Session;
        var backup = hunk.Action == HunkAction.Discard ? await _backups.BackUpAsync(session.Root, GitStash.BackupMessage, session.Executable, token) : null;
        var result = await _hunks.ApplyAsync(session.Root, hunk, session.Executable, token);
        var what = hunk.Selected is { Count: var count } ? $"{count} {(count == 1 ? "line" : "lines")}" : "a hunk";
        return result switch
        {
            HunkApplyResult.Applied => hunk.Action switch
            {
                HunkAction.Stage => $"Staged {what} of {hunk.Path}.",
                HunkAction.Unstage => $"Unstaged {what} of {hunk.Path}.",
                _ => $"Discarded {what} of {hunk.Path}. To get it back: git stash apply {backup}"
            },
            HunkApplyResult.NotFound => throw Refusal(ChangedMessage),
            _ => throw Refusal($"'{hunk.Path}' can only be staged or discarded as a whole file (it is new, deleted, renamed, binary or its mode changed).")
        };
    }

    // Nothing was applied: a warning with the reason, like any refusal.
    private static GitCommandException Refusal(string message) =>
        new(message, new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
}
