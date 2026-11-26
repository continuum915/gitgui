using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Parses <c>git log -z --name-status --format=&lt;HistoryParser.SummaryFormat&gt;</c> for one file. Each record is the
/// summary, NUL, then a newline before the status code, then one path (two for a rename or copy), all NUL separated:
/// <c>summary\0\nR100\0old\0new\0summary\0\nM\0path\0</c>.
/// </summary>
public static class FileHistoryParser
{
    public static IReadOnlyList<FileRevision> Parse(string output)
    {
        var tokens = output.Split('\0');
        var revisions = new List<FileRevision>();
        var i = 0;
        while (i < tokens.Length)
        {
            if (tokens[i].Trim('\n', '\r').Length == 0)
            {
                i++;
                continue;
            }

            var summary = HistoryParser.ParseSummary(tokens[i].Trim('\n', '\r'));
            i++;
            if (i < tokens.Length && tokens[i].StartsWith('\n'))
            {
                var (file, used) = ReadFile(tokens, i);
                revisions.Add(new FileRevision(summary, file));
                i += used;
            }
        }

        return revisions;
    }

    // One status code and its one or two paths, read through HistoryParser.ParseNameStatus.
    private static (GitCommitFile File, int Used) ReadFile(string[] tokens, int index)
    {
        var code = tokens[index].Trim();
        var used = code.Length > 0 && code[0] is 'R' or 'C' ? 3 : 2;
        if (index + used > tokens.Length)
        {
            throw new FormatException("Unexpected git log output.");
        }

        var record = string.Join('\0', tokens.Skip(index).Take(used).Select(token => token.TrimStart('\n')));
        return (HistoryParser.ParseNameStatus(record)[0], used);
    }

    /// <summary>Parses <c>ls-files -z</c>: one path per NUL.</summary>
    public static IReadOnlyList<string> ParseFiles(string output) =>
        output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
}
