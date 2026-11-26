using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// One file's history (<c>log --follow --diff-merges=first-parent</c>), its uncommitted change and the tracked files.
/// Read-only. Git's <c>--skip</c> is applied before the path filter with <c>--follow</c>, so a longer list is a new read
/// with a larger count, never a page further on.
/// </summary>
public sealed class GitFileHistoryService : IGitFileHistoryService
{
    private static readonly string[] Quiet = ["-c", "core.quotepath=off", "-c", "color.ui=never", "--literal-pathspecs"];

    private readonly IGitProcessRunner _processRunner;

    public GitFileHistoryService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<FileHistoryPage> LogAsync(
        string repositoryPath,
        FileHistoryStart start,
        string path,
        int take,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var result = await RunAsync(
            repositoryPath,
            executable,
            [
                .. Quiet, "log", "-z", "--follow", "--diff-merges=first-parent", "-M", "--name-status", "--decorate=full",
                $"--format={HistoryParser.SummaryFormat}", $"--max-count={take + 1}", start.Revision, "--", path
            ],
            cancellationToken);

        if (result.ExitCode != 0 && start.IsHead && !await HasCommitsAsync(repositoryPath, executable, cancellationToken))
        {
            return FileHistoryPage.Empty;
        }

        result.EnsureSuccess("Unable to read the file's history.");
        var revisions = FileHistoryParser.Parse(result.StandardOutput);
        return new FileHistoryPage(revisions.Take(take).ToArray(), revisions.Count > take);
    }

    public async Task<GitCommitFile?> UncommittedAsync(
        string repositoryPath,
        string path,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (!await HasCommitsAsync(repositoryPath, executable, cancellationToken))
        {
            return null;
        }

        var status = await DiffHeadAsync(repositoryPath, executable, "--name-status", path, cancellationToken);
        if (HistoryParser.ParseNameStatus(status).FirstOrDefault() is not { } file)
        {
            return null;
        }

        var counts = HistoryParser.ParseNumStat(await DiffHeadAsync(repositoryPath, executable, "--numstat", path, cancellationToken));
        return counts.TryGetValue(file.Path, out var count) ? file with { Added = count.Added, Deleted = count.Deleted } : file;
    }

    public async Task<IReadOnlyList<string>> TrackedFilesAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(repositoryPath, executable, ["-c", "core.quotepath=off", "ls-files", "-z"], cancellationToken);
        result.EnsureSuccess("Unable to list the tracked files.");
        return FileHistoryParser.ParseFiles(result.StandardOutput);
    }

    private async Task<string> DiffHeadAsync(string repositoryPath, GitExecutableInfo executable, string format, string path, CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            repositoryPath,
            executable,
            [.. Quiet, "diff", "--no-ext-diff", "--no-textconv", "--no-renames", "-z", format, "HEAD", "--", path],
            cancellationToken);
        result.EnsureSuccess("Unable to read the file's uncommitted changes.");
        return result.StandardOutput;
    }

    private async Task<bool> HasCommitsAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken) =>
        (await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken)).ExitCode == 0;

    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
}
