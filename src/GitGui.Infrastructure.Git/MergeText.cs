using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Pure reading of merge-related Git output: merge-tree conflicts, prepared messages and refusals.</summary>
public static class MergeText
{
    /// <summary>
    /// <c>git merge-tree --write-tree --name-only --no-messages -z</c> output: the tree id, then each conflicted path,
    /// all NUL-terminated. A path is listed once per conflicted stage; this returns each once, in Git's order.
    /// </summary>
    public static IReadOnlyList<string> ConflictPaths(string output) =>
        output.Split('\0').Skip(1).Where(path => path.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>A prepared message without its comment lines and trailing blank lines; null when nothing is left.</summary>
    public static string? WithoutComments(string text, char commentChar)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Where(line => !line.StartsWith(commentChar));
        var kept = string.Join('\n', lines).Trim();
        return kept.Length == 0 ? null : kept;
    }

    /// <summary><c>core.commentChar</c> as Git reports it: a single character, otherwise the default '#'.</summary>
    public static char CommentChar(string configured) =>
        configured.Trim() is { Length: 1 } single ? single[0] : '#';

    /// <summary>
    /// The exception for a merge that left no merge state and did not move HEAD. Known reasons are refusals with a plain
    /// explanation; anything else is an error with Git's text in the details.
    /// </summary>
    public static GitCommandException Refusal(GitCommandResult result)
    {
        var text = result.StandardError + "\n" + result.StandardOutput;
        if (Has(text, "would be overwritten"))
        {
            return new GitCommandException(
                "The merge would overwrite uncommitted changes. Commit or stash them first, or let the merge stash them. Nothing was changed.",
                result,
                isRefusal: true);
        }

        if (Has(text, "not possible to fast-forward"))
        {
            return new GitCommandException(
                "The branches have diverged, so a fast-forward is not possible. Choose another merge mode. Nothing was changed.",
                result,
                isRefusal: true);
        }

        return Has(text, "unrelated histories")
            ? new GitCommandException("These branches share no history, so Git refused to merge them. Nothing was changed.", result, isRefusal: true)
            : new GitCommandException("Git did not merge. Nothing was changed; see the details.", result);
    }

    private static bool Has(string text, string marker) => text.Contains(marker, StringComparison.OrdinalIgnoreCase);
}
