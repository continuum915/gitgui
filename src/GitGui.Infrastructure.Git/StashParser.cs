using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Parses <c>git stash list -z</c> output in <see cref="Format"/>, and Git's stash subjects.</summary>
public static class StashParser
{
    public const char Field = '\x1f';

    /// <summary>Id, parents, commit time, then the reflog subject last because it may contain anything.</summary>
    public const string Format = "%H%x1f%P%x1f%ct%x1f%gs";

    private const string WipPrefix = "WIP on ";
    private const string OnPrefix = "On ";
    private const string NoBranch = "(no branch)";

    public static IReadOnlyList<GitStash> ParseList(string output) =>
        output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(record => record.Trim('\n', '\r'))
            .Where(record => record.Length > 0)
            .Select((record, index) => ParseRecord(index, record))
            .ToArray();

    private static GitStash ParseRecord(int index, string record)
    {
        var fields = record.Split(Field, 4);
        if (fields.Length < 4)
        {
            throw new FormatException("Unexpected git stash list output.");
        }

        var parents = fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var date = DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[2], System.Globalization.CultureInfo.InvariantCulture));
        var (branch, message) = ParseSubject(fields[3]);
        return new GitStash(index, fields[0], fields[3], parents, date) { Branch = branch, Message = message };
    }

    /// <summary>
    /// "WIP on main: 1a2b3c4 Fix" → (main, "WIP on main"); "On main: my note" → (main, "my note"); anything else (a
    /// stash made with <c>stash store</c>) is the message as it is, with no branch.
    /// </summary>
    public static (string? Branch, string Message) ParseSubject(string subject)
    {
        // A branch name cannot contain ':', so the first ": " ends it.
        if (subject.StartsWith(WipPrefix, StringComparison.Ordinal) && subject.IndexOf(": ", StringComparison.Ordinal) is var wipEnd and > 0)
        {
            var branch = subject[WipPrefix.Length..wipEnd];
            return (branch == NoBranch ? null : branch, subject[..wipEnd]);
        }

        if (subject.StartsWith(OnPrefix, StringComparison.Ordinal) && subject.IndexOf(": ", StringComparison.Ordinal) is var onEnd and > 0)
        {
            var branch = subject[OnPrefix.Length..onEnd];
            var message = subject[(onEnd + 2)..];
            return (branch == NoBranch ? null : branch, message.Length > 0 ? message : subject);
        }

        return (null, subject);
    }
}
