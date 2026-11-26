using System.Globalization;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Reads the current branch's editable commits: the first-parent line from
/// HEAD back to the newest merge, the root, or the 200-commit cap, and the default start (the fork point).
/// </summary>
internal static class RebaseRangeReader
{
    // One record per commit: id, parents, author, author date (unix), then the full message.
    private const string Format = "--format=%x1e%H%x00%P%x00%an%x00%at%x00%B";

    private static readonly string[] ForkCandidates =
        ["refs/remotes/origin/HEAD", "refs/remotes/origin/main", "refs/remotes/origin/master", "refs/heads/main", "refs/heads/master"];

    public static async Task<RebaseRange> ReadAsync(RebaseGit git, string? startId)
    {
        var head = await git.CommitIdAsync("HEAD")
            ?? throw new GitCommandException("This branch has no commits yet, so there is nothing to edit.", Empty, isRefusal: true);
        var line = await LineAsync(git);
        var (editable, limit) = Editable(line);
        var upstream = await git.UpstreamAsync(string.Empty);
        var pushedFrom = upstream is null ? int.MaxValue : await UnpushedCountAsync(git, upstream);

        // Starts: every editable commit's parent on the line, newest first; the last one is the limit commit itself.
        var marked = line.Select((commit, i) => commit.Commit with { Pushed = i >= pushedFrom }).ToList();
        var starts = marked.Skip(1).Take(editable).ToList();
        var commits = marked.Take(editable).ToList();
        var (start, reason) = startId is null ? await DefaultStartAsync(git, head, upstream, starts) : (startId, null);
        var index = IndexOf(starts, start);
        var range = commits.Take(index + 1).Reverse().ToList();
        return new RebaseRange(head, start, range, starts)
        {
            Limit = limit,
            LimitId = starts.Count > 0 && limit != RebaseRangeLimit.None ? starts[^1].Id : null,
            DefaultReason = reason,
            Upstream = upstream is null ? null : MergeCommand.ShortName(upstream) ?? upstream
        };
    }

    private static int IndexOf(List<RebaseRangeCommit> starts, string start)
    {
        var index = starts.FindIndex(commit => commit.Id == start);
        return index >= 0
            ? index
            : throw new GitCommandException(
                "That commit isn't on the part of this branch that can be edited (after the newest merge, the first commit, or 200 commits back).",
                Empty,
                isRefusal: true);
    }

    private static GitCommandResult Empty => new(1, string.Empty, string.Empty);

    private sealed record LineCommit(RebaseRangeCommit Commit, int Parents);

    /// <summary>HEAD's first-parent line, newest first, one past the cap so the cap commit can be a start.</summary>
    private static async Task<List<LineCommit>> LineAsync(RebaseGit git)
    {
        var result = await git.RunAsync(["log", "--no-color", "--first-parent", "-n", (RebaseRangeRules.Cap + 1).ToString(CultureInfo.InvariantCulture), Format, "HEAD", "--"]);
        result.EnsureSuccess("Git could not list this branch's commits.");
        List<LineCommit> line = [];
        foreach (var record in result.StandardOutput.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = record.Split('\0', 5);
            if (parts.Length < 5)
            {
                continue;
            }

            var message = parts[4].Replace("\r", string.Empty, StringComparison.Ordinal).TrimEnd('\n');
            var date = long.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : DateTimeOffset.MinValue;
            var parents = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            line.Add(new LineCommit(new RebaseRangeCommit(parts[0], message.Split('\n')[0], message, parts[2], date), parents));
        }

        return line;
    }

    /// <summary>How many commits from HEAD can be rewritten, and what ends them.</summary>
    private static (int Count, RebaseRangeLimit Limit) Editable(IReadOnlyList<LineCommit> line)
    {
        for (var i = 0; i < line.Count; i++)
        {
            if (line[i].Parents > 1)
            {
                return (i, RebaseRangeLimit.Merge);
            }

            if (line[i].Parents == 0)
            {
                return (i, RebaseRangeLimit.Root);
            }

            if (i == RebaseRangeRules.Cap)
            {
                return (i, RebaseRangeLimit.Cap);
            }
        }

        return (line.Count, RebaseRangeLimit.None);
    }

    /// <summary>The number of commits from HEAD along the first-parent line that are not on <paramref name="upstream"/>.</summary>
    private static async Task<int> UnpushedCountAsync(RebaseGit git, string upstream)
    {
        var result = await git.RunAsync(["rev-list", "--count", "--first-parent", "-n", (RebaseRangeRules.Cap + 1).ToString(CultureInfo.InvariantCulture), "HEAD", "^" + upstream, "--"]);
        return result.ExitCode == 0 && int.TryParse(result.StandardOutput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ? count : int.MaxValue;
    }

    /// <summary>The fork point (merge base with the upstream when ahead, else with the remote's default branch), else 10 back.</summary>
    private static async Task<(string Start, string? Reason)> DefaultStartAsync(RebaseGit git, string head, string? upstream, IReadOnlyList<RebaseRangeCommit> starts)
    {
        if (starts.Count == 0)
        {
            throw new GitCommandException("There are no commits to edit here: HEAD is a merge commit or the first commit.", Empty, isRefusal: true);
        }

        foreach (var candidate in upstream is null ? ForkCandidates : [upstream, .. ForkCandidates])
        {
            if (await ForkPointAsync(git, head, candidate) is { } id && starts.Any(commit => commit.Id == id))
            {
                var name = candidate == "refs/remotes/origin/HEAD" ? await SymbolicAsync(git, candidate) : candidate;
                return (id, $"Since it forked from {MergeCommand.ShortName(name) ?? name}");
            }
        }

        var fallback = Math.Min(RebaseRangeRules.FallbackCount, starts.Count) - 1;
        return (starts[fallback].Id, $"The last {fallback + 1} commits");
    }

    /// <summary>The merge base of HEAD and <paramref name="candidate"/>, or null when there is none or it is HEAD itself.</summary>
    private static async Task<string?> ForkPointAsync(RebaseGit git, string head, string candidate)
    {
        if (await git.CommitIdAsync(candidate) is not { } tip || tip == head)
        {
            return null;
        }

        var mergeBase = await git.RunAsync(["merge-base", head, tip]);
        var id = mergeBase.StandardOutput.Trim();
        return mergeBase.ExitCode == 0 && id != head ? id : null;
    }

    private static async Task<string> SymbolicAsync(RebaseGit git, string name)
    {
        var result = await git.RunAsync(["symbolic-ref", "--quiet", name]);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : name;
    }
}
