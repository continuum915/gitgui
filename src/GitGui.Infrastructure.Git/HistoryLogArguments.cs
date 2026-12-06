using System.Globalization;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>The revisions and limits <c>git log</c> gets for a <see cref="HistoryQuery"/>, ending with <c>--</c>.</summary>
internal static class HistoryLogArguments
{
    /// <param name="followFile">The path is one file: follow it across renames.</param>
    public static IReadOnlyList<string> For(HistoryQuery query, bool followFile = false)
    {
        var arguments = new List<string>();
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            arguments.Add($"--grep={query.Text.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(query.Author))
        {
            arguments.Add($"--author={query.Author.Trim()}");
        }

        if (arguments.Count > 0)
        {
            // The words as typed, not patterns, in any case (both --grep and --author).
            arguments.AddRange(["--regexp-ignore-case", "--fixed-strings"]);
        }

        if (query.Since is { } since)
        {
            arguments.Add($"--since={since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} 00:00:00");
        }

        if (query.Until is { } until)
        {
            arguments.Add($"--until={until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} 23:59:59");
        }

        if (followFile)
        {
            arguments.Add("--follow");
        }

        // Every branch, remote branch and tag; date order keeps each child above its parents across the tips.
        arguments.AddRange(query.Branches == HistoryBranches.All ? ["--date-order", "--branches", "--remotes", "--tags", "--"] : ["HEAD", "--"]);
        if (Pathspec(query.Path) is { } pathspec)
        {
            arguments.Add(pathspec);
        }

        return arguments;
    }

    /// <summary>The path from the repository root as Git writes it (forward slashes, no leading ./ or /), or null for none.</summary>
    public static string? Pathspec(string? path)
    {
        var trimmed = path?.Replace('\\', '/').Trim().TrimStart('/');
        while (trimmed?.StartsWith("./", StringComparison.Ordinal) == true)
        {
            trimmed = trimmed[2..];
        }

        trimmed = trimmed?.TrimEnd('/');
        return string.IsNullOrEmpty(trimmed) || trimmed == "." ? null : trimmed;
    }
}
