using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Clone and init. The target is checked first, and a failed or cancelled run leaves nothing behind (see <see cref="CreateFolder"/>).</summary>
public sealed class GitRepositoryCreateService : IGitRepositoryCreateService
{
    // git init -b arrived in Git 2.28; the app accepts Git from 2.23.
    private static readonly GitVersion InitBranchOption = new(2, 28, 0);

    // git clone names its remote "origin"; the server's phases show as "origin: Counting objects 40%".
    private const string CloneRemote = "origin";
    private const string CheckingOutFiles = "Checking out files";

    private readonly IGitProcessRunner _processRunner;

    public GitRepositoryCreateService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public CreateTarget InspectTarget(string location, string folderName) => CreateFolder.Inspect(location, folderName);

    public async Task<GitCloneResult> CloneAsync(
        string url,
        string path,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("A URL is required.", nameof(url));
        }

        var folder = CreateFolder.Prepare(path);
        await RunOrCleanUpAsync(folder, async token =>
        {
            // "--": a URL or path starting with '-' can never be read as an option.
            var result = await _processRunner.RunStreamingAsync(
                executable.ExecutablePath, folder.WorkingDirectory, ["clone", "--progress", "--", url.Trim(), folder.Path],
                line => Report(line, progress), token);
            if (result.ExitCode != 0)
            {
                // Details without the hundreds of redrawn progress lines.
                throw CloneFailure.For(url.Trim(), result with { StandardError = ProgressFreeText.Strip(result.StandardError) });
            }
        }, cancellationToken);

        return new GitCloneResult(folder.Path, File.Exists(Path.Combine(folder.Path, ".gitmodules")));
    }

    public async Task InitAsync(
        string path,
        string initialBranch,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(initialBranch) || initialBranch.StartsWith('-'))
        {
            throw new ArgumentException("That is not a branch name.", nameof(initialBranch));
        }

        var folder = CreateFolder.Prepare(path);
        var hasBranchOption = GitVersion.TryParse(executable.Version) is not { } version || version.CompareTo(InitBranchOption) >= 0;
        await RunOrCleanUpAsync(folder, async token =>
        {
            if (hasBranchOption)
            {
                await RunAsync(executable, folder.WorkingDirectory, ["init", "-b", initialBranch, "--", folder.Path], token);
                return;
            }

            // Older Git: the same result in two steps (HEAD points at the unborn branch).
            await RunAsync(executable, folder.WorkingDirectory, ["init", "--", folder.Path], token);
            await RunAsync(executable, folder.Path, ["symbolic-ref", "HEAD", $"refs/heads/{initialBranch}"], token);
        }, cancellationToken);
    }

    private static async Task RunOrCleanUpAsync(CreateFolder folder, Func<CancellationToken, Task> run, CancellationToken cancellationToken)
    {
        try
        {
            await run(cancellationToken);
        }
        catch (Exception exception)
        {
            // A cleanup that cannot finish replaces the original error, so the user learns what is left on disk.
            await folder.CleanUpAsync(exception is OperationCanceledException ? "Cancelled." : exception.Message);
            throw;
        }
    }

    private async Task RunAsync(GitExecutableInfo executable, string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(executable.ExecutablePath, workingDirectory, arguments, cancellationToken);
        result.EnsureSuccess("Git could not create the repository.");
    }

    private static void Report(string line, IProgress<GitProgress>? progress)
    {
        if (progress is not null && GitProgressParser.Parse(line, CloneRemote) is { } report)
        {
            // A clone's checkout fills a new folder, not the user's files: it keeps its own name and is safe to stop.
            progress.Report(report.ChangesFiles ? report with { Phase = CheckingOutFiles, ChangesFiles = false } : report);
        }
    }
}
