using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Pure reading for the commit actions: the cherry-pick candidate list and the order picked commits replay in.</summary>
public static class CommitActionText
{
    /// <summary>
    /// <c>git log -z --cherry-mark --right-only --format=%m&lt;US&gt;<see cref="HistoryParser.SummaryFormat"/></c> output:
    /// '=' marks a commit whose change is already in HEAD; a commit with more than one parent is a merge.
    /// </summary>
    public static IReadOnlyList<CherryPickCandidate> ParseCandidates(string output) =>
        output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(record => record.Trim('\n', '\r'))
            .Where(record => record.Length > 0)
            .Select(record =>
            {
                var split = record.IndexOf(HistoryParser.Field, StringComparison.Ordinal);
                if (split < 0)
                {
                    throw new FormatException("Unexpected git log output.");
                }

                var commit = HistoryParser.ParseSummary(record[(split + 1)..]);
                return new CherryPickCandidate(commit, record[..split] == "=", commit.IsMerge);
            })
            .ToList();

    /// <summary>
    /// The ticked <paramref name="commitIds"/> in the order a cherry-pick applies them: oldest first, by their place in the
    /// (newest-first) candidate list. An id that is not a candidate is a caller error.
    /// </summary>
    public static IReadOnlyList<RebaseCommit> OldestFirst(CherryPickPreview candidates, IReadOnlyList<string> commitIds)
    {
        var ticked = commitIds.ToHashSet(StringComparer.Ordinal);
        var known = candidates.Candidates.Select(candidate => candidate.Commit.Id).ToHashSet(StringComparer.Ordinal);
        if (ticked.FirstOrDefault(id => !known.Contains(id)) is { } unknown)
        {
            throw new ArgumentException($"{unknown} is not among the commits that can be cherry-picked.", nameof(commitIds));
        }

        return candidates.Candidates
            .Where(candidate => ticked.Contains(candidate.Commit.Id))
            .Reverse()
            .Select(candidate => new RebaseCommit(candidate.Commit.Id, candidate.Commit.Subject))
            .ToList();
    }
}
