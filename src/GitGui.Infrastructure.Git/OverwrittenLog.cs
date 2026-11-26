using System.Globalization;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Reads a short log of commits about to be lost (a force push replaces them, a force delete leaves them unreachable):
/// id, parents, author, date and subject per record.
/// </summary>
public static class OverwrittenLog
{
    /// <summary>Fields separated by unit separators; <c>git log -z</c> ends each record with NUL.</summary>
    public const string Format = "%H%x1f%P%x1f%an%x1f%aI%x1f%s";

    public static IReadOnlyList<GitCommitSummary> Parse(string output) =>
        output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(record => record.TrimStart('\n').Split('\x1f'))
            .Where(fields => fields.Length == 5)
            .Select(fields => new GitCommitSummary(
                fields[0],
                fields[4],
                fields[2],
                DateTimeOffset.Parse(fields[3], CultureInfo.InvariantCulture),
                fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .ToList();
}
