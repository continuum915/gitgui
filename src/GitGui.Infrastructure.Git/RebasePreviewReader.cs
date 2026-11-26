using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Reads what a rebase would do without moving any ref: ancestry, the commits to replay, and a simulated replay that
/// finds the first conflict. The simulation writes only dangling objects.
/// </summary>
internal static class RebasePreviewReader
{
    // commit-tree needs an identity; this one only ever names dangling preview commits.
    private static readonly string[] PreviewIdentity = ["-c", "user.name=GitGui preview", "-c", "user.email=preview@localhost"];

    public static async Task<RebasePreview> ReadAsync(RebaseGit git, string ontoRef)
    {
        var heads = await git.ResolveAsync(ontoRef);
        var argument = await git.RefArgumentAsync(ontoRef);
        if (await git.IsAncestorAsync(heads.OntoId, heads.HeadId))
        {
            return new RebasePreview(RebasePreviewKind.UpToDate, [], heads, argument);
        }

        if (await git.IsAncestorAsync(heads.HeadId, heads.OntoId))
        {
            return new RebasePreview(RebasePreviewKind.FastForward, [], heads, argument)
            {
                FastForwardCount = await git.CountAsync($"{heads.HeadId}..{heads.OntoId}")
            };
        }

        var listed = await git.RunAsync(
            ["log", "--no-color", "--reverse", "--cherry-mark", "--right-only", "--no-merges", RebaseText.CommitFormat, $"{heads.OntoId}...{heads.HeadId}", "--"]);
        listed.EnsureSuccess("Git could not list the commits to rebase.");
        var (commits, dropped) = RebaseText.ParseCommits(listed.StandardOutput);
        var upstream = await git.UpstreamAsync(string.Empty);
        var preview = new RebasePreview(RebasePreviewKind.Replay, commits, heads, argument)
        {
            Dropped = dropped,
            Flattened = await git.CountAsync("--merges", $"{heads.OntoId}..{heads.HeadId}"),
            Upstream = upstream is null ? null : MergeCommand.ShortName(upstream) ?? upstream,
            Pushed = upstream is null ? 0 : await PushedAsync(git, heads, upstream)
        };
        return await SimulateAsync(git, preview);
    }

    /// <summary>
    /// How many non-merge commits in <c>onto..HEAD</c> are reachable from <paramref name="upstream"/>: replayed or dropped, each
    /// one leaves the remote branch diverged. The same count decides the Force push offer afterwards (<c>RewritesUpstreamAsync</c>).
    /// </summary>
    private static async Task<int> PushedAsync(RebaseGit git, RebaseCommits heads, string upstream) =>
        await git.CountAsync("--no-merges", heads.HeadId, "^" + heads.OntoId)
        - await git.CountAsync("--no-merges", heads.HeadId, "^" + heads.OntoId, "^" + upstream);

    /// <summary>
    /// Replays each commit with <c>merge-tree --merge-base=&lt;c&gt;^</c> onto the previous step's result, chained through
    /// <c>commit-tree</c>, until the first conflict.
    /// </summary>
    private static async Task<RebasePreview> SimulateAsync(RebaseGit git, RebasePreview preview)
    {
        var (stop, unknown) = await ReplayAsync(git, preview.Heads.OntoId, preview.Commits);
        return unknown is not null ? Unknown(preview, unknown)
            : stop is not null ? preview with { Kind = RebasePreviewKind.Conflicts, StopsAt = stop }
            : preview;
    }

    /// <summary>
    /// Replays <paramref name="commits"/> in order onto <paramref name="start"/> (rebase and cherry-pick alike): the first
    /// conflict, or why there is no prediction (Git older than 2.40, more than 100 commits, a step Git could not simulate).
    /// </summary>
    internal static async Task<(RebaseStop? Stop, string? UnknownReason)> ReplayAsync(RebaseGit git, string start, IReadOnlyList<RebaseCommit> commits)
    {
        if (CannotPreview(git, commits.Count) is { } reason)
        {
            return (null, reason);
        }

        var parent = start;
        for (var index = 0; index < commits.Count; index++)
        {
            var commit = commits[index];
            var (tree, paths) = await MergeStepAsync(git, commit.Id + "^", parent, commit.Id);
            if (paths is not null)
            {
                return (new RebaseStop(index + 1, commit, paths), null);
            }

            var next = tree is null ? null : await CommitTreeAsync(git, tree, parent);
            if (next is null)
            {
                return (null, "No conflict preview: Git could not simulate the replay");
            }

            parent = next;
        }

        return (null, null);
    }

    /// <summary>Why no conflict preview is possible for <paramref name="count"/> commits with this Git, or null.</summary>
    internal static string? CannotPreview(RebaseGit git, int count) =>
        !GitRebaseSupport.CanPreviewConflicts(git.Executable.Version)
            ? $"No conflict preview with Git {git.Executable.Version} (needs 2.40)"
            : count > GitRebaseSupport.ConflictPreviewLimit
            ? $"No conflict preview for more than {GitRebaseSupport.ConflictPreviewLimit} commits"
            : null;

    /// <summary>
    /// One simulated step, <c>merge-tree --write-tree --merge-base=&lt;base&gt; &lt;ours&gt; &lt;theirs&gt;</c>: the clean
    /// result's tree, or the conflicted paths; both null when Git could not simulate it.
    /// </summary>
    internal static async Task<(string? Tree, IReadOnlyList<string>? ConflictPaths)> MergeStepAsync(RebaseGit git, string mergeBase, string ours, string theirs)
    {
        var tree = await git.RunAsync(
            ["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", $"--merge-base={mergeBase}", ours, theirs]);
        return tree.ExitCode switch
        {
            0 => (tree.StandardOutput.Split('\0')[0].Trim(), null),
            1 => (null, MergeText.ConflictPaths(tree.StandardOutput)),
            _ => (null, null)
        };
    }

    internal static async Task<string?> CommitTreeAsync(RebaseGit git, string tree, string parent)
    {
        var made = await git.RunAsync([.. PreviewIdentity, "commit-tree", "--no-gpg-sign", tree, "-p", parent, "-m", "rebase preview"]);
        return made.ExitCode == 0 ? made.StandardOutput.Trim() : null;
    }

    private static RebasePreview Unknown(RebasePreview preview, string reason) =>
        preview with { Kind = RebasePreviewKind.Unknown, UnknownReason = reason };
}
