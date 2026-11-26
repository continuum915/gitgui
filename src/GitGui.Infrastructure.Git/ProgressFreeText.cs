using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Makes Git's stderr from a <c>--progress</c> run readable as Details: each progress phase keeps only its final line
/// ("Receiving objects: 100% (606/606), 47.80 MiB | 14.47 MiB/s, done."), the CR redraws before it go. Errors, hints,
/// ref lines and anything else stay as Git wrote them.
/// </summary>
public static class ProgressFreeText
{
    public static string Strip(string stderr)
    {
        ArgumentNullException.ThrowIfNull(stderr);
        var kept = new List<string>();
        GitProgress? previous = null;
        // A redrawn line is "first\rsecond\r…\rfinal"; of a run of one phase's lines only the last is kept, as a terminal shows it.
        foreach (var shown in Lines(stderr))
        {
            var progress = GitProgressParser.Parse(shown);
            if (progress is not null && previous is not null && SamePhase(previous, progress))
            {
                kept[^1] = shown.TrimEnd();
            }
            else
            {
                kept.Add(progress is null ? shown : shown.TrimEnd());
            }

            previous = progress;
        }

        return string.Join("\n", kept);
    }

    // Lines end at LF or CR; an empty piece between CRs is not a line, an empty LF line is kept.
    private static IEnumerable<string> Lines(string stderr) =>
        stderr.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .SelectMany(line => line.Length == 0 ? [line] : line.Split('\r', StringSplitOptions.RemoveEmptyEntries));

    private static bool SamePhase(GitProgress left, GitProgress right) =>
        left.Remote == right.Remote && string.Equals(left.Phase, right.Phase, StringComparison.Ordinal);
}
