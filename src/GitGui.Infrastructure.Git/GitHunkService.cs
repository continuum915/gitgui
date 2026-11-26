using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitHunkService : IGitHunkService
{
    private readonly IGitProcessRunner _processRunner;

    public GitHunkService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<HunkApplyResult> ApplyAsync(
        string repositoryPath,
        GitHunkRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var diff = await _processRunner.RunBytesAsync(executable.ExecutablePath, repositoryPath, DiffArguments(request), null, cancellationToken);
        diff.EnsureSuccess("Unable to read the diff.");

        var parsed = HunkPatch.Parse(diff.Output);
        if (!parsed.IsSupported)
        {
            return parsed.Hunks.Count == 0 && diff.Output.Length == 0 ? HunkApplyResult.NotFound : HunkApplyResult.Unsupported;
        }

        var patch = parsed.Build(request.OldStart, request.Lines, request.Selected, reverse: request.Action != HunkAction.Stage);
        if (patch is null)
        {
            return HunkApplyResult.NotFound;
        }

        var applied = await _processRunner.RunBytesAsync(executable.ExecutablePath, repositoryPath, ApplyArguments(request.Action), patch, cancellationToken);
        if (applied.ExitCode != 0)
        {
            // git apply is all or nothing: a rejected patch changed nothing, so this is a refusal, not a failure.
            var verb = request.Action switch { HunkAction.Stage => "stage", HunkAction.Unstage => "unstage", _ => "discard" };
            throw new GitCommandException($"Could not {verb} the hunk.", new GitCommandResult(applied.ExitCode, string.Empty, applied.StandardError), isRefusal: true);
        }

        return HunkApplyResult.Applied;
    }

    /// <summary>The same comparison the diff view shows, with fixed a/ b/ prefixes so <c>git apply</c> reads the paths whatever the user's diff config.</summary>
    private static IReadOnlyList<string> DiffArguments(GitHunkRequest request) =>
    [
        "-c", "core.quotepath=off", "-c", "color.ui=never",
        "--literal-pathspecs", "diff", "--no-ext-diff", "--no-textconv", "--no-color", "--src-prefix=a/", "--dst-prefix=b/",
        .. request.Action == HunkAction.Unstage ? ["--cached"] : Array.Empty<string>(),
        "--", request.Path
    ];

    /// <summary>Stage: into the index. Unstage: reversed out of the index. Discard: reversed in the working tree.</summary>
    public static IReadOnlyList<string> ApplyArguments(HunkAction action) => action switch
    {
        HunkAction.Stage => ["apply", "--cached", "--whitespace=nowarn", "-"],
        HunkAction.Unstage => ["apply", "--cached", "--reverse", "--whitespace=nowarn", "-"],
        _ => ["apply", "--reverse", "--whitespace=nowarn", "-"]
    };
}
