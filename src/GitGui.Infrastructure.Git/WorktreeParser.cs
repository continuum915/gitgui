using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Reads <c>git worktree list --porcelain</c>: blank-line separated records of "worktree &lt;path&gt;", "HEAD &lt;id&gt;",
/// "branch refs/heads/&lt;name&gt;" or "detached", "bare", "locked [reason]", "prunable [reason]". Git before 2.31 prints
/// no prunable line, so a folder that does not exist counts as missing either way.
/// </summary>
internal static class WorktreeParser
{
    private const string BranchPrefix = "refs/heads/";

    public static IReadOnlyList<GitWorktree> Parse(string output, Func<string, bool> folderExists)
    {
        var worktrees = new List<GitWorktree>();
        foreach (var record in output.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            if (Read(record, worktrees.Count == 0, folderExists) is { } worktree)
            {
                worktrees.Add(worktree);
            }
        }

        return worktrees;
    }

    private static GitWorktree? Read(string record, bool isMain, Func<string, bool> folderExists)
    {
        var fields = record.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', 2))
            .GroupBy(parts => parts[0])
            .ToDictionary(group => group.Key, group => group.First().Length > 1 ? group.First()[1] : string.Empty);
        if (!fields.TryGetValue("worktree", out var rawPath) || rawPath.Length == 0)
        {
            return null;
        }

        var path = Normalize(rawPath);
        var branch = fields.TryGetValue("branch", out var reference) && reference.StartsWith(BranchPrefix, StringComparison.Ordinal) ? reference[BranchPrefix.Length..] : null;
        return new GitWorktree(path, fields.GetValueOrDefault("HEAD", string.Empty), branch)
        {
            IsMain = isMain,
            IsBare = fields.ContainsKey("bare"),
            IsLocked = fields.ContainsKey("locked"),
            LockReason = fields.TryGetValue("locked", out var reason) && reason.Length > 0 ? reason : null,
            IsMissing = fields.ContainsKey("prunable") || !folderExists(path)
        };
    }

    // Git prints forward slashes on Windows.
    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd('\\', '/') is { Length: > 0 } full ? full : path;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
