using System.Globalization;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>The revisions and limits <c>git log</c> gets for a <see cref="HistoryQuery"/>, ending with <c>--</c>.</summary>
internal static class HistoryLogArguments
{
    public static IReadOnlyList<string> For(HistoryQuery query)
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

        arguments.AddRange(["HEAD", "--"]);
        return arguments;
    }
}
