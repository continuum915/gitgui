using System.Globalization;
using System.Text.RegularExpressions;
using GitGui.Application.Abstractions;
using GitGui.Application.Diff;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed partial class GitCompareService : IGitCompareService
{
    private const int MaxDiffChars = 1_000_000;

    // commit-tree needs an identity; this one only ever names dangling compare commits.
    private static readonly string[] SnapshotIdentity = ["-c", "user.name=GitGui compare", "-c", "user.email=compare@localhost"];

    private readonly IGitProcessRunner _runner;
    private readonly DiffWhitespace? _whitespace;

    /// <param name="whitespace">Shared Ignore whitespace option for file diffs shown to the user; null shows every change.</param>
    public GitCompareService(IGitProcessRunner runner, DiffWhitespace? whitespace = null)
    {
        _runner = runner;
        _whitespace = whitespace;
    }

    public Task<CompareSide> SnapshotAsync(string worktreePath, bool includeUncommitted, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        new CompareSnapshot(_runner, worktreePath, executable, cancellationToken).ReadAsync(includeUncommitted);

    public async Task<CompareSide> ResolveAsync(string repositoryPath, string fullRef, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (!fullRef.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new ArgumentException("A compare side must be a full ref such as refs/heads/main.", nameof(fullRef));
        }

        var commit = await RevParseAsync(repositoryPath, fullRef + "^{commit}", executable, cancellationToken);
        var tree = await RevParseAsync(repositoryPath, fullRef + "^{tree}", executable, cancellationToken);
        if (commit is null || tree is null)
        {
            throw new GitCommandException($"{fullRef} no longer names a commit. Refresh and choose again.", new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
        }

        return new CompareSide(tree, commit);
    }

    public async Task<CompareBase?> MergeBaseAsync(string repositoryPath, string? headA, string? headB, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (headA is null || headB is null)
        {
            return null;
        }

        RequireId(headA);
        RequireId(headB);
        var found = await RunAsync(repositoryPath, ["merge-base", headA, headB], executable, cancellationToken);
        if (found.ExitCode == 1)
        {
            return null;
        }

        found.EnsureSuccess("Git could not find where the two sides forked.");
        var counts = await RunAsync(repositoryPath, ["rev-list", "--count", "--left-right", $"{headA}...{headB}"], executable, cancellationToken);
        counts.EnsureSuccess("Git could not count the commits on each side.");
        var parts = counts.StandardOutput.Split('\t', StringSplitOptions.TrimEntries);
        return new CompareBase(found.StandardOutput.Trim(), Number(parts[0]), Number(parts.ElementAtOrDefault(1)));
    }

    public async Task<CompareFileList> ListAsync(string repositoryPath, string fromTree, string toTree, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RequireId(fromTree);
        RequireId(toTree);
        if (fromTree == toTree)
        {
            return CompareFileList.Empty;
        }

        var names = await DiffTreeAsync(repositoryPath, fromTree, toTree, "--name-status", executable, cancellationToken);
        var counts = HistoryParser.ParseNumStat(await DiffTreeAsync(repositoryPath, fromTree, toTree, "--numstat", executable, cancellationToken));
        var all = HistoryParser.ParseNameStatus(names);
        var files = all
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .Take(GitCompareSupport.MaxFiles)
            .Select(file => counts.TryGetValue(file.Path, out var count) ? file with { Added = count.Added, Deleted = count.Deleted } : file)
            .ToArray();
        return new CompareFileList(files, all.Count);
    }

    public async Task<GitDiffContent> FileDiffAsync(string repositoryPath, string fromTree, string toTree, GitCommitFile file, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RequireId(fromTree);
        RequireId(toTree);
        var paths = file.OriginalPath is null ? [file.Path] : new[] { file.OriginalPath, file.Path };
        var result = await _runner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            [.. CompareGit.Quiet, "--literal-pathspecs", "diff-tree", "-r", "-p", "-M", "--no-ext-diff", "--no-textconv", "--no-color", .. DiffWhitespace.Arguments(_whitespace), fromTree, toTree, "--", .. paths],
            cancellationToken,
            MaxDiffChars);
        if (result.OutputTruncated)
        {
            return new GitDiffContent(GitDiffKind.TooLarge, string.Empty, "This diff is too large to display.");
        }

        result.EnsureSuccess("Unable to read the diff.");
        return GitDiffService.Classify(result.StandardOutput);
    }

    public async Task<CompareConflicts> ConflictsAsync(string repositoryPath, CompareSide a, CompareSide b, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (await MergeBaseAsync(repositoryPath, a.HeadId, b.HeadId, executable, cancellationToken) is null)
        {
            return CompareConflicts.NotRun(CompareConflictCheck.NoBase);
        }

        if (!GitCompareSupport.CanCheckConflicts(executable.Version))
        {
            return CompareConflicts.NotRun(CompareConflictCheck.TooOldGit);
        }

        var commitA = await CommitOfAsync(repositoryPath, a, executable, cancellationToken);
        var commitB = await CommitOfAsync(repositoryPath, b, executable, cancellationToken);
        var merged = await RunAsync(repositoryPath, ["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", commitA, commitB], executable, cancellationToken);
        return merged.ExitCode switch
        {
            0 => new CompareConflicts(CompareConflictCheck.Done, []),
            1 => new CompareConflicts(CompareConflictCheck.Done, MergeText.ConflictPaths(merged.StandardOutput)),
            _ => throw new GitCommandException("Git could not check the two sides for conflicts.", merged)
        };
    }

    /// <summary>The side's commit, or a dangling commit of its snapshot tree on top of it when it has uncommitted changes.</summary>
    private async Task<string> CommitOfAsync(string root, CompareSide side, GitExecutableInfo executable, CancellationToken token)
    {
        if (!side.HasUncommitted)
        {
            return side.HeadId!;
        }

        RequireId(side.TreeId);
        var made = await RunAsync(root, [.. SnapshotIdentity, "commit-tree", "--no-gpg-sign", side.TreeId, "-p", side.HeadId!, "-m", "compare snapshot"], executable, token);
        made.EnsureSuccess("Git could not prepare the conflict check.");
        return made.StandardOutput.Trim();
    }

    private async Task<string> DiffTreeAsync(string root, string from, string to, string format, GitExecutableInfo executable, CancellationToken token)
    {
        var result = await RunAsync(root, ["diff-tree", "-r", "-z", "-M", format, from, to], executable, token);
        result.EnsureSuccess("Unable to list the files that differ.");
        return result.StandardOutput;
    }

    private async Task<string?> RevParseAsync(string root, string name, GitExecutableInfo executable, CancellationToken token)
    {
        var result = await RunAsync(root, ["rev-parse", "--verify", "--quiet", name], executable, token);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private Task<GitCommandResult> RunAsync(string root, IReadOnlyList<string> arguments, GitExecutableInfo executable, CancellationToken token) =>
        _runner.RunAsync(executable.ExecutablePath, root, [.. CompareGit.Quiet, .. arguments], token);

    private static int Number(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;

    // Ids are hexadecimal only, so they can never be read as an option or a revision expression.
    private static void RequireId(string id)
    {
        if (!HexId().IsMatch(id))
        {
            throw new ArgumentException("That is not an object id.", nameof(id));
        }
    }

    [GeneratedRegex("^[0-9a-f]{40}([0-9a-f]{24})?$")]
    private static partial Regex HexId();
}
