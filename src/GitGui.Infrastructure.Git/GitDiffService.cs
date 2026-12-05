using GitGui.Application.Abstractions;
using GitGui.Application.Diff;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitDiffService : IGitDiffService
{
    private const int MaxOutputChars = 1_000_000;

    private readonly IGitProcessRunner _processRunner;
    private readonly DiffWhitespace? _whitespace;

    /// <param name="whitespace">Shared Ignore whitespace option for diffs shown to the user; null shows every change.</param>
    public GitDiffService(IGitProcessRunner processRunner, DiffWhitespace? whitespace = null)
    {
        _processRunner = processRunner;
        _whitespace = whitespace;
    }

    public async Task<GitDiffContent> GetDiffAsync(
        string repositoryPath,
        GitDiffTarget target,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (target.Path.EndsWith('/'))
        {
            return new GitDiffContent(
                GitDiffKind.Unsupported,
                string.Empty,
                "Untracked folder: stage it to include its files.");
        }

        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            BuildArguments(target, DiffWhitespace.Arguments(_whitespace)),
            cancellationToken,
            MaxOutputChars);

        if (result.OutputTruncated)
        {
            return new GitDiffContent(GitDiffKind.TooLarge, string.Empty, "This diff is too large to display.");
        }

        // `diff --no-index` exits 1 when files differ; that is a successful comparison.
        var isFailure = target.Side == GitDiffSide.Untracked ? result.ExitCode > 1 : result.ExitCode != 0;
        if (isFailure)
        {
            result.EnsureSuccess("Unable to read the diff.");
        }

        return Classify(result.StandardOutput);
    }

    private static IReadOnlyList<string> BuildArguments(GitDiffTarget target, IReadOnlyList<string> whitespace)
    {
        string[] common =
        [
            "-c", "core.quotepath=off", "-c", "color.ui=never",
            "--literal-pathspecs", "diff", "--no-ext-diff", "--no-textconv", "--no-color", .. whitespace
        ];

        return target.Side switch
        {
            GitDiffSide.Untracked => [.. common, "--no-index", "--", "/dev/null", target.Path],
            GitDiffSide.Staged => [.. common, "--cached", "--", .. Paths(target)],
            GitDiffSide.Uncommitted => [.. common, "HEAD", "--", .. Paths(target)],
            _ => [.. common, "--", .. Paths(target)]
        };
    }

    private static IEnumerable<string> Paths(GitDiffTarget target) =>
        target.OriginalPath is null ? [target.Path] : [target.OriginalPath, target.Path];

    internal static GitDiffContent Classify(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return new GitDiffContent(GitDiffKind.Empty, string.Empty, "No differences to show.");
        }

        var isBinary = output.Contains("\nBinary files ", StringComparison.Ordinal)
                       || output.StartsWith("Binary files ", StringComparison.Ordinal)
                       || output.Contains("GIT binary patch", StringComparison.Ordinal);

        return isBinary
            ? new GitDiffContent(GitDiffKind.Binary, string.Empty, "Binary file: contents are not shown.")
            : new GitDiffContent(GitDiffKind.Text, output);
    }
}
