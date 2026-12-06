using System.Text.RegularExpressions;
using GitGui.Application.Abstractions;
using GitGui.Application.Diff;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed partial class GitHistoryService : IGitHistoryService
{
    private const int MaxDiffChars = 1_000_000;
    private const int MaxFiles = 500;

    private static readonly string[] Quiet = ["-c", "core.quotepath=off", "-c", "color.ui=never"];

    private readonly IGitProcessRunner _processRunner;
    private readonly DiffWhitespace? _whitespace;

    /// <param name="whitespace">Shared Ignore whitespace option for file diffs shown to the user; null shows every change.</param>
    public GitHistoryService(IGitProcessRunner processRunner, DiffWhitespace? whitespace = null)
    {
        _processRunner = processRunner;
        _whitespace = whitespace;
    }

    public async Task<IReadOnlyList<GitCommitSummary>> GetLogAsync(
        string repositoryPath,
        HistoryQuery query,
        int skip,
        int take,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (skip < 0 || take <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(take), "A page needs a non-negative skip and a positive size.");
        }

        if (!await HasCommitsAsync(repositoryPath, executable, cancellationToken))
        {
            return [];
        }

        var result = await RunAsync(
            repositoryPath,
            executable,
            [.. Quiet, "log", "-z", "--decorate=full", $"--format={HistoryParser.SummaryFormat}", $"--skip={skip}", $"--max-count={take}",
                .. HistoryLogArguments.For(query, await IsFileAsync(repositoryPath, query.Path, executable, cancellationToken))],
            cancellationToken);
        result.EnsureSuccess("Unable to read the history.");
        return HistoryParser.ParseLog(result.StandardOutput);
    }

    public async Task<string?> ResolveCommitAsync(
        string repositoryPath,
        string hexId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (!HexPrefix().IsMatch(hexId))
        {
            return null;
        }

        // Ambiguous or unknown ids, and ids of trees or blobs, fail quietly.
        var result = await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "--quiet", $"{hexId}^{{commit}}"], cancellationToken);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    public async Task<GitCommitDetails> GetDetailsAsync(
        string repositoryPath,
        string commitId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireId(commitId);

        // Header and body are read together; the body is last because it may contain anything.
        var show = await RunAsync(
            repositoryPath,
            executable,
            [.. Quiet, "show", "--no-patch", "-z", "--decorate=full", $"--format={HistoryParser.SummaryFormat}%x1f%B", commitId, "--"],
            cancellationToken);
        show.EnsureSuccess("Unable to read the commit.");
        var (summary, body) = SplitHeader(show.StandardOutput);

        // Name-status against the first parent so a merge lists what it brought in, not nothing.
        var files = await DiffTreeAsync(repositoryPath, executable, summary, "--name-status", cancellationToken);
        var counts = HistoryParser.ParseNumStat(await DiffTreeAsync(repositoryPath, executable, summary, "--numstat", cancellationToken));

        var changed = HistoryParser.ParseNameStatus(files)
            .Take(MaxFiles)
            .Select(file => counts.TryGetValue(file.Path, out var count) ? file with { Added = count.Added, Deleted = count.Deleted } : file)
            .ToArray();
        return new GitCommitDetails(summary, body.Trim(), changed);
    }

    // What the commit changed, against its first parent (the empty tree for a root commit), in the given -z format.
    private async Task<string> DiffTreeAsync(string repositoryPath, GitExecutableInfo executable, GitCommitSummary summary, string format, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> arguments = summary.IsRoot
            ? [.. Quiet, "diff-tree", "--root", "-r", "-z", format, "-M", "--no-commit-id", summary.Id]
            : [.. Quiet, "diff-tree", "-r", "-z", format, "-M", summary.ParentIds[0], summary.Id];
        var result = await RunAsync(repositoryPath, executable, arguments, cancellationToken);
        result.EnsureSuccess("Unable to list the files in the commit.");
        return result.StandardOutput;
    }

    public async Task<GitDiffContent> GetFileDiffAsync(
        string repositoryPath,
        string commitId,
        GitCommitFile file,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireId(commitId);
        var details = await GetDetailsAsync(repositoryPath, commitId, executable, cancellationToken);
        var paths = file.OriginalPath is null ? [file.Path] : new[] { file.OriginalPath, file.Path };

        string[] range = details.Summary.IsRoot ? ["--root", details.Summary.Id] : [details.Summary.ParentIds[0], details.Summary.Id];
        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            [.. Quiet, "--literal-pathspecs", "diff-tree", "-p", "-M", "--no-ext-diff", "--no-textconv", "--no-color", .. DiffWhitespace.Arguments(_whitespace), "--no-commit-id", .. range, "--", .. paths],
            cancellationToken,
            MaxDiffChars);

        if (result.OutputTruncated)
        {
            return new GitDiffContent(GitDiffKind.TooLarge, string.Empty, "This diff is too large to display.");
        }

        result.EnsureSuccess("Unable to read the diff.");
        return GitDiffService.Classify(result.StandardOutput);
    }

    // The id is hexadecimal only, so it can never be read as an option or a revision expression.
    private static void RequireId(string commitId)
    {
        if (!HexId().IsMatch(commitId))
        {
            throw new ArgumentException("That is not a commit id.", nameof(commitId));
        }
    }

    private static (GitCommitSummary Summary, string Body) SplitHeader(string output)
    {
        var fields = output.TrimEnd('\0').Split(HistoryParser.Field, HistoryParser.SummaryFields + 1);
        if (fields.Length <= HistoryParser.SummaryFields)
        {
            throw new FormatException("Unexpected git show output.");
        }

        return (HistoryParser.ParseSummary(string.Join(HistoryParser.Field, fields.Take(HistoryParser.SummaryFields))), fields[HistoryParser.SummaryFields]);
    }

    // A path: that names one file at HEAD is followed across renames; a folder (or a path HEAD no longer has) is not.
    private async Task<bool> IsFileAsync(string repositoryPath, string? path, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        if (HistoryLogArguments.Pathspec(path) is not { } pathspec)
        {
            return false;
        }

        var tree = await RunAsync(repositoryPath, executable, ["ls-tree", "-z", "HEAD", "--", pathspec], cancellationToken);
        return tree.ExitCode == 0 && tree.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries) is [var entry]
            && entry.Split(' ') is [_, "blob", ..] && entry.EndsWith($"\t{pathspec}", StringComparison.Ordinal);
    }

    private async Task<bool> HasCommitsAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken) =>
        (await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken)).ExitCode == 0;

    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);

    [GeneratedRegex("^[0-9a-fA-F]{7,64}$")]
    private static partial Regex HexId();

    [GeneratedRegex("^[0-9a-fA-F]{4,40}$")]
    private static partial Regex HexPrefix();
}
