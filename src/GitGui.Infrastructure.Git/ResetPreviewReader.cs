using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// What resetting HEAD to a commit would do, read without changing anything: the commits
/// leaving the branch, how many only the reflog would keep, how many are on the upstream, and the files a hard reset loses
/// or replaces.
/// </summary>
public static class ResetPreviewReader
{
    private const char Unit = '\u001f';
    private static readonly GitCommandResult NoResult = new(1, string.Empty, string.Empty);

    /// <summary>
    /// <c>git log -z --format=%H%x1f%s</c> output, newest first, capped at <see cref="CommitActionSupport.LeavingLimit"/>
    /// (Git is asked for no more, the cap only guards the shape).
    /// </summary>
    public static IReadOnlyList<RebaseCommit> ParseLeaving(string output) =>
        output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(record => record.Trim('\n', '\r'))
            .Where(record => record.Length > 0)
            .Select(record => record.Split(Unit, 2) is [var id, var subject] && id.Length > 0
                ? new RebaseCommit(id, subject)
                : throw new FormatException("Unexpected git log output."))
            .Take(CommitActionSupport.LeavingLimit)
            .ToList();

    /// <summary>NUL-separated path lists (<c>-z</c>) as one sorted list without repeats.</summary>
    public static IReadOnlyList<string> ParsePaths(params string[] outputs) =>
        outputs.SelectMany(output => output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            .Where(path => path.Trim('\n', '\r').Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>The upstream as people say it: <c>refs/remotes/origin/main</c> → "origin/main"; another ref stays whole.</summary>
    public static string? UpstreamName(string? fullRef) =>
        fullRef is null ? null : MergeCommand.ShortName(fullRef) ?? fullRef;

    internal static async Task<ResetPreview> ReadAsync(RebaseGit git, string targetId)
    {
        var (head, target) = await ResolveAsync(git, targetId);
        var log = await git.RunAsync(
            ["log", "-z", "--no-color", $"--max-count={CommitActionSupport.LeavingLimit}", "--format=%H%x1f%s", head, "^" + target, "--"]);
        log.EnsureSuccess("Git could not list the commits leaving the branch.");
        var leavingCount = await git.CountAsync(head, "^" + target);
        var branch = await BranchAsync(git);
        var upstream = branch is null ? null : await git.UpstreamAsync(string.Empty);
        return new ResetPreview(head, target, ParseLeaving(log.StandardOutput))
        {
            LeavingCount = leavingCount,
            Forward = await git.CountAsync(target, "^" + head),
            Unique = leavingCount == 0 ? 0 : await UniqueAsync(git, head, target, branch),
            Upstream = UpstreamName(upstream),
            Pushed = leavingCount == 0 || upstream is null ? 0 : leavingCount - await git.CountAsync(head, "^" + target, "^" + upstream),
            LostPaths = await LostPathsAsync(git),
            OverwrittenUntracked = await OverwrittenAsync(git, head, target)
        };
    }

    /// <summary>HEAD and the target as full ids; refused when HEAD is unborn or the target names no commit.</summary>
    internal static async Task<(string Head, string Target)> ResolveAsync(RebaseGit git, string targetId)
    {
        if (!CommitActionCommand.IsCommitId(targetId))
        {
            throw new ArgumentException($"'{targetId}' is not a commit id.", nameof(targetId));
        }

        var head = await git.CommitIdAsync("HEAD")
            ?? throw new GitCommandException("This branch has no commits yet, so there is nothing to reset.", NoResult, isRefusal: true);
        var target = await git.CommitIdAsync(targetId)
            ?? throw new GitCommandException($"{OperationFiles.ShortId(targetId)} no longer names a commit. Refresh and choose again.", NoResult, isRefusal: true);
        return (head, target);
    }

    /// <summary>The checked-out branch as a full ref, or null on a detached HEAD.</summary>
    internal static async Task<string?> BranchAsync(RebaseGit git)
    {
        var result = await git.RunAsync(["symbolic-ref", "-q", "HEAD"]);
        var name = result.StandardOutput.Trim();
        return result.ExitCode == 0 && name.StartsWith("refs/heads/", StringComparison.Ordinal) ? name : null;
    }

    /// <summary>Tracked paths with uncommitted changes, staged or not: what a hard reset drops (untracked files are kept).</summary>
    internal static async Task<IReadOnlyList<string>> LostPathsAsync(RebaseGit git)
    {
        var worktree = await git.RunAsync(["diff", "--name-only", "-z", "--no-renames", "HEAD", "--"]);
        worktree.EnsureSuccess("Git could not list the uncommitted changes.");
        var staged = await git.RunAsync(["diff", "--cached", "--name-only", "-z", "--no-renames", "HEAD", "--"]);
        staged.EnsureSuccess("Git could not list the staged changes.");
        return ParsePaths(worktree.StandardOutput, staged.StandardOutput);
    }

    /// <summary>Leaving commits reachable from no other branch and no remote-tracking ref (the current branch is excluded).</summary>
    private static Task<int> UniqueAsync(RebaseGit git, string head, string target, string? branch)
    {
        // For --branches, --exclude takes the name without refs/heads/; branch names cannot hold glob characters.
        string[] exclude = branch is null ? [] : ["--exclude=" + branch["refs/heads/".Length..]];
        return git.CountAsync([head, "^" + target, "--not", .. exclude, "--branches", "--remotes"]);
    }

    /// <summary>Paths the target adds that are untracked files now: a hard reset replaces them without a word (probed).</summary>
    private static async Task<IReadOnlyList<string>> OverwrittenAsync(RebaseGit git, string head, string target)
    {
        var added = await git.RunAsync(["diff", "--name-only", "-z", "--no-renames", "--diff-filter=A", head, target, "--"]);
        added.EnsureSuccess("Git could not compare the target with HEAD.");
        var outputs = new List<string>();
        foreach (var batch in PathBatcher.Batch(ParsePaths(added.StandardOutput)))
        {
            // No --exclude-standard: an ignored file at such a path is replaced too.
            var untracked = await git.RunAsync(["--literal-pathspecs", "ls-files", "--others", "-z", "--", .. batch]);
            untracked.EnsureSuccess("Git could not list the untracked files.");
            outputs.Add(untracked.StandardOutput);
        }

        return ParsePaths([.. outputs]);
    }
}
