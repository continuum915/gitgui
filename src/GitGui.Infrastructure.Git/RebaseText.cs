using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Pure reading of rebase-related Git output: the commit list and refusals.</summary>
public static class RebaseText
{
    /// <summary>The <c>git log</c> format <see cref="ParseCommits"/> reads: mark, full id and subject, NUL-separated.</summary>
    public const string CommitFormat = "--format=%m%x00%H%x00%s";

    /// <summary>
    /// <c>git log --cherry-mark --right-only --format=<see cref="CommitFormat"/></c> output: commits marked '=' are already
    /// in the other side (patch-equivalent) and are counted as dropped; the rest are replayed, in the order given.
    /// </summary>
    public static (IReadOnlyList<RebaseCommit> Commits, int Dropped) ParseCommits(string output)
    {
        List<RebaseCommit> commits = [];
        var dropped = 0;
        foreach (var line in output.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
        {
            var parts = line.Split('\0');
            if (parts.Length < 3)
            {
                continue;
            }

            if (parts[0] == "=")
            {
                dropped++;
            }
            else
            {
                commits.Add(new RebaseCommit(parts[1], parts[2]));
            }
        }

        return (commits, dropped);
    }

    /// <summary>
    /// The exception for a <paramref name="action"/> ("rebase", "continue the rebase") that changed nothing. Known reasons
    /// get a plain explanation; any other is still a refusal, with Git's text in the details.
    /// </summary>
    public static GitCommandException Refusal(GitCommandResult result, string action)
    {
        var text = result.StandardError + "\n" + result.StandardOutput;
        string message;
        if (Has(text, "would be overwritten"))
        {
            message = $"Git did not {action}: it would overwrite uncommitted changes. Commit or stash them first. Nothing was changed.";
        }
        else if (Has(text, "unmerged") || Has(text, "conflict"))
        {
            message = $"Git did not {action}: some files still have conflicts. Resolve them and mark them resolved first. Nothing was changed.";
        }
        else if (Has(text, "unstaged changes") || Has(text, "uncommitted changes") || Has(text, "local changes"))
        {
            message = $"Git did not {action}: there are unstaged changes. Stage or stash them first. Nothing was changed.";
        }
        else
        {
            message = $"Git did not {action}. Nothing was changed; see the details.";
        }

        return new GitCommandException(message, result, isRefusal: true);
    }

    private static bool Has(string text, string marker) => text.Contains(marker, StringComparison.OrdinalIgnoreCase);
}
