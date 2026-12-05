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
            // The words as typed, not a pattern, in any case.
            arguments.AddRange([$"--grep={query.Text.Trim()}", "--regexp-ignore-case", "--fixed-strings"]);
        }

        arguments.AddRange(["HEAD", "--"]);
        return arguments;
    }
}
