using System.Globalization;
using System.Text.RegularExpressions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Reads Git's progress lines (stderr with <c>--progress</c>, one CR- or LF-terminated line at a time):
/// "Receiving objects:  42% (254/606), 7.31 MiB | 14.47 MiB/s", "remote: Counting objects: 100% (607/607), done.",
/// "Enumerating objects: 910, done." and a server's own status lines ("remote: Analyzing objects... (3/3) (5 ms)").
/// Anything else (errors, hints, URLs, banners, ref lines, "Fetching origin") gives null.
/// </summary>
public static partial class GitProgressParser
{
    private const string GitUpdatingFiles = "Updating files";

    /// <summary>What the app calls Git's "Updating files" (a fast-forward rewriting the working tree).</summary>
    public const string UpdatingYourFiles = "Updating your files";

    /// <param name="line">One line of Git's stderr, without its CR or LF.</param>
    /// <param name="remoteName">The remote's name for server phases ("origin"), or null when not known.</param>
    public static GitProgress? Parse(string line, string? remoteName = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        var server = ServerPrefix().Match(line);
        var text = (server.Success ? line[server.Length..] : line).TrimEnd();
        var report = Percent(text) ?? Count(text) ?? (server.Success ? Status(text) : null);
        if (report is null)
        {
            return null;
        }

        report = server.Success ? report with { Remote = true, RemoteName = remoteName } : report;
        return report.Phase == GitUpdatingFiles ? report with { Phase = UpdatingYourFiles, ChangesFiles = true } : report;
    }

    // "Receiving objects:  42% (254/606), 7.31 MiB | 14.47 MiB/s[, done.]"
    private static GitProgress? Percent(string text)
    {
        var match = PercentLine().Match(text);
        if (!match.Success)
        {
            return null;
        }

        return new GitProgress(Phase(match), int.Parse(match.Groups["percent"].Value, CultureInfo.InvariantCulture))
        {
            Done = Number(match.Groups["done"]),
            Total = Number(match.Groups["total"]),
            Transferred = Text(match.Groups["size"]),
            Rate = Text(match.Groups["rate"])
        };
    }

    // "Enumerating objects: 910, done." (a phase that counts up without knowing its total)
    private static GitProgress? Count(string text)
    {
        var match = CountLine().Match(text);
        return match.Success ? new GitProgress(Phase(match), null) : null;
    }

    // A server's own status ("Analyzing objects... (3/3) (5 ms)", Azure Repos style): phase only, no percent.
    private static GitProgress? Status(string text)
    {
        var match = StatusLine().Match(text);
        return match.Success ? new GitProgress(match.Groups["phase"].Value + "…", null) : null;
    }

    private static string Phase(Match match) => match.Groups["phase"].Value.Trim();

    private static long? Number(Group group) =>
        group.Success ? long.Parse(group.Value, CultureInfo.InvariantCulture) : null;

    private static string? Text(Group group) => group.Success ? group.Value : null;

    [GeneratedRegex(@"^remote:\s?")]
    private static partial Regex ServerPrefix();

    [GeneratedRegex(@"^\s*(?<phase>\p{L}[\p{L} ]*):\s+(?<percent>\d{1,3})%(?:\s+\((?<done>\d+)/(?<total>\d+)\))?(?:,\s+(?<size>\d+(?:\.\d+)?\s+\p{L}+)\s+\|\s+(?<rate>\d+(?:\.\d+)?\s+\p{L}+/s))?")]
    private static partial Regex PercentLine();

    [GeneratedRegex(@"^\s*(?<phase>\p{Lu}[\p{L} ]*):\s+\d+(?:,\s+done\.)?$")]
    private static partial Regex CountLine();

    [GeneratedRegex(@"^\s*(?<phase>\p{Lu}\p{Ll}*(?: \p{Ll}+){0,4})(?:\.\.\.|…)(?:\s*done)?(?:\s*\(\d+/\d+\))?(?:\s*\(\d+ ?ms\))?$")]
    private static partial Regex StatusLine();
}
