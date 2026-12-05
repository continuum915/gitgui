using System.Globalization;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Reads <c>git for-each-ref refs/tags</c> lines written with <see cref="Format"/>.</summary>
public static class TagParser
{
    /// <summary>Name, object type, the peeled commit (annotated only), the object, and the date; NUL between fields.</summary>
    public const string Format = "%(refname:strip=2)%00%(objecttype)%00%(*objectname)%00%(*objecttype)%00%(objectname)%00%(creatordate:iso-strict)";

    /// <summary>Tags pointing at something other than a commit (a tree or a blob) are left out.</summary>
    public static IReadOnlyList<GitTag> Parse(string output)
    {
        var tags = new List<GitTag>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.TrimEnd('\r').Split('\0');
            if (fields.Length < 6 || fields[0].Length == 0)
            {
                continue;
            }

            var annotated = fields[1] == "tag";
            var (commit, type) = annotated ? (fields[2], fields[3]) : (fields[4], fields[1]);
            if (type != "commit" || commit.Length == 0)
            {
                continue;
            }

            var date = DateTimeOffset.TryParse(fields[5], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : (DateTimeOffset?)null;
            tags.Add(new GitTag(fields[0], commit, annotated, date));
        }

        return tags;
    }
}
