using System.Text.RegularExpressions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Parses the machine format requested from <c>git for-each-ref</c>.</summary>
internal static partial class BranchParser
{
    private const char Field = '\u001f';
    private const char Record = '\u001e';
    private const string LocalPrefix = "refs/heads/";
    private const string RemotePrefix = "refs/remotes/";

    /// <summary>Fields: full ref, HEAD marker, upstream, upstream track, object id, subject, worktree path.</summary>
    public static string Format(bool withWorktreePath) =>
        string.Join("%1f", "%(refname)", "%(HEAD)", "%(upstream:short)", "%(upstream:track)", "%(objectname)", "%(contents:subject)",
            withWorktreePath ? "%(worktreepath)" : string.Empty) + "%1e";

    /// <summary>
    /// Parses the output. <paramref name="currentRoot"/> is this worktree's root, so only other worktrees are reported.
    /// <paramref name="remotes"/> are the configured remotes (<c>git remote</c>), which say where a remote's name ends.
    /// </summary>
    public static IReadOnlyList<GitBranch> Parse(string output, string currentRoot, IReadOnlyList<string>? remotes = null)
    {
        var branches = new List<GitBranch>();
        foreach (var record in output.Split(Record, StringSplitOptions.RemoveEmptyEntries))
        {
            var text = record.Trim('\n', '\r');
            if (text.Length == 0)
            {
                continue;
            }

            var fields = text.Split(Field);
            if (fields.Length < 7)
            {
                throw new FormatException("Unexpected git for-each-ref output.");
            }

            if (ParseBranch(fields, currentRoot, remotes ?? []) is { } branch)
            {
                branches.Add(branch);
            }
        }

        return [.. branches.Where(b => !b.IsRemote).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase),
                .. branches.Where(b => b.IsRemote).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static GitBranch? ParseBranch(string[] fields, string currentRoot, IReadOnlyList<string> remotes)
    {
        var fullRef = fields[0];
        var isRemote = fullRef.StartsWith(RemotePrefix, StringComparison.Ordinal);
        if (!isRemote && !fullRef.StartsWith(LocalPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var name = fullRef[(isRemote ? RemotePrefix.Length : LocalPrefix.Length)..];

        // origin/HEAD is a pointer to another remote branch, not a branch of its own.
        if (isRemote && name.EndsWith("/HEAD", StringComparison.Ordinal))
        {
            return null;
        }

        var (ahead, behind, gone) = ParseTrack(fields[3]);
        return new GitBranch(name, fullRef, fields[4])
        {
            IsRemote = isRemote,
            Remote = isRemote ? RemoteOf(name, remotes) : null,
            IsCurrent = fields[1] == "*",
            Upstream = fields[2].Length == 0 ? null : fields[2],
            Ahead = ahead,
            Behind = behind,
            UpstreamGone = gone,
            TipSubject = fields[5],
            WorktreePath = OtherWorktree(fields[6], currentRoot)
        };
    }

    // A remote's name may contain '/', so the longest configured remote that prefixes the name wins. Refs left over from a
    // removed remote fall back to the first segment.
    private static string? RemoteOf(string name, IReadOnlyList<string> remotes) =>
        remotes.Where(remote => name.StartsWith(remote + "/", StringComparison.Ordinal)).MaxBy(remote => remote.Length)
        ?? (name.IndexOf('/') is > 0 and var slash ? name[..slash] : null);

    // "[ahead 2, behind 1]", "[ahead 2]", "[behind 1]", "[gone]" or empty.
    private static (int Ahead, int Behind, bool Gone) ParseTrack(string track)
    {
        if (track == "[gone]")
        {
            return (0, 0, true);
        }

        return (Count(AheadPattern().Match(track)), Count(BehindPattern().Match(track)), false);
    }

    private static int Count(Match match) => match.Success ? int.Parse(match.Groups[1].Value) : 0;

    private static string? OtherWorktree(string path, string currentRoot) =>
        path.Length == 0 || SamePath(path, currentRoot) ? null : path;

    private static bool SamePath(string left, string right) =>
        string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');

    [GeneratedRegex(@"ahead (\d+)")]
    private static partial Regex AheadPattern();

    [GeneratedRegex(@"behind (\d+)")]
    private static partial Regex BehindPattern();
}
