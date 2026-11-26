using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Changes;

public interface IRepositoryChangesWorkflow
{
    Task<OperationOutcome> ApplyAsync(FileActionRequest request, CancellationToken cancellationToken = default);
}

public sealed class RepositoryChangesWorkflow : IRepositoryChangesWorkflow
{
    private readonly MutationRunner _runner;
    private readonly IGitIndexService _index;

    public RepositoryChangesWorkflow(MutationRunner runner, IGitIndexService index)
    {
        _runner = runner;
        _index = index;
    }

    public Task<OperationOutcome> ApplyAsync(FileActionRequest request, CancellationToken cancellationToken = default)
    {
        var verb = request.Action == FileAction.Stage ? "Stage" : "Unstage";
        var plan = new MutationPlan(
            verb,
            request.SessionId,
            request.Revision,
            (snapshot, _) => Task.FromResult(Check(request, snapshot)),
            (snapshot, token) => WriteAsync(request, snapshot, token));

        return _runner.RunAsync(plan, cancellationToken);
    }

    private static string? Check(FileActionRequest request, RepositorySnapshot snapshot)
    {
        if (request.Paths.Count == 0)
        {
            return "Nothing to apply.";
        }

        foreach (var path in request.Paths)
        {
            var file = snapshot.Find(path);
            if (file is null)
            {
                return $"'{path}' is no longer listed. Review the current changes and try again.";
            }

            if (file.IsUnmerged)
            {
                return $"'{path}' has merge conflicts. Resolve them in your merge tool first.";
            }

            var eligible = request.Action == FileAction.Stage ? file.HasWorkingTreeChange : file.HasStagedChange;
            if (!eligible)
            {
                return $"'{path}' has nothing to {request.Action.ToString().ToLowerInvariant()}.";
            }
        }

        return null;
    }

    private async Task<string> WriteAsync(FileActionRequest request, RepositorySnapshot snapshot, CancellationToken token)
    {
        var files = request.Paths.Select(path => snapshot.Find(path)!).ToArray();
        var session = snapshot.Session;

        if (request.Action == FileAction.Stage)
        {
            await _index.StageAsync(session.Root, files.Select(file => file.Path).ToArray(), session.Executable, token);
            return $"Staged {Describe(files)}.";
        }

        // A staged rename occupies two index paths; unstaging must restore both sides.
        var paths = files.SelectMany(file => file.OriginalPath is null ? [file.Path] : new[] { file.OriginalPath, file.Path });
        await _index.UnstageAsync(session.Root, paths.Distinct().ToArray(), session.Executable, token);
        return $"Unstaged {Describe(files)}.";
    }

    private static string Describe(IReadOnlyList<GitFileStatus> files) =>
        files.Count == 1 ? $"'{files[0].Path}'" : $"{files.Count} files";
}
