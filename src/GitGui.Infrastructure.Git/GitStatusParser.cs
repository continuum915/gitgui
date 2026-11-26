using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitStatusParser : IGitStatusParser
{
    public GitRepositoryStatus Parse(string porcelainV2Output)
    {
        var entries = porcelainV2Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var header = new BranchHeader();
        var files = new List<GitFileStatus>();

        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];

            if (header.TryApply(entry))
            {
                continue;
            }

            // Rename/copy records are followed by a separate NUL-terminated original path.
            var originalPath = entry.StartsWith("2 ", StringComparison.Ordinal) && index + 1 < entries.Length
                ? entries[++index]
                : null;

            var file = ParseFileEntry(entry, originalPath);
            if (file is not null)
            {
                files.Add(file);
            }
        }

        return new GitRepositoryStatus(header.ToStatus(), files, files.Any(file => file.IsUnmerged));
    }

    private static GitFileStatus? ParseFileEntry(string entry, string? originalPath)
    {
        if (entry.StartsWith("1 ", StringComparison.Ordinal))
        {
            return ParseOrdinaryEntry(entry);
        }

        if (entry.StartsWith("2 ", StringComparison.Ordinal))
        {
            return ParseRenameOrCopyEntry(entry, originalPath);
        }

        if (entry.StartsWith("u ", StringComparison.Ordinal))
        {
            return ParseUnmergedEntry(entry);
        }

        if (entry.StartsWith("? ", StringComparison.Ordinal))
        {
            return new GitFileStatus(entry[2..], null, GitFileState.Untracked, GitFileState.Untracked, false);
        }

        return entry.StartsWith("! ", StringComparison.Ordinal)
            ? new GitFileStatus(entry[2..], null, GitFileState.Ignored, GitFileState.Ignored, false)
            : null;
    }

    private static GitFileStatus ParseOrdinaryEntry(string entry)
    {
        var parts = entry.Split(' ', 9, StringSplitOptions.None);
        var xy = parts[1];
        var path = parts[^1];

        return new GitFileStatus(
            path,
            null,
            ParseFileState(xy[0]),
            ParseFileState(xy[1]),
            false);
    }

    private static GitFileStatus ParseRenameOrCopyEntry(string entry, string? originalPath)
    {
        var parts = entry.Split(' ', 10, StringSplitOptions.None);
        var xy = parts[1];
        var path = parts[^1];

        return new GitFileStatus(
            path,
            originalPath,
            ParseFileState(xy[0]),
            ParseFileState(xy[1]),
            false);
    }

    private static GitFileStatus ParseUnmergedEntry(string entry)
    {
        var parts = entry.Split(' ', 11, StringSplitOptions.None);
        var xy = parts[1];
        var path = parts[^1];

        return new GitFileStatus(
            path,
            null,
            ParseFileState(xy[0]),
            ParseFileState(xy[1]),
            true);
    }

    private static GitFileState ParseFileState(char value) => value switch
    {
        ' ' => GitFileState.Unmodified,
        'M' => GitFileState.Modified,
        'A' => GitFileState.Added,
        'D' => GitFileState.Deleted,
        'R' => GitFileState.Renamed,
        'C' => GitFileState.Copied,
        'U' => GitFileState.UpdatedButUnmerged,
        '?' => GitFileState.Untracked,
        '!' => GitFileState.Ignored,
        _ => GitFileState.Unmodified
    };
}
