using System.Globalization;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Parses <c>git blame --porcelain</c>. Each line is a header <c>&lt;sha&gt; &lt;orig&gt; &lt;final&gt; [&lt;count&gt;]</c>, then,
/// the first time a commit appears, its details (<c>author</c>, <c>author-time</c>, <c>author-tz</c>, <c>summary</c>,
/// <c>previous &lt;sha&gt; &lt;path&gt;</c> or <c>boundary</c>, <c>filename</c>), then the line's text after a TAB.
/// Public, like <see cref="StashParser"/>, so unit tests can feed it probe output.
/// </summary>
public static class BlameParser
{
    public static BlameFile Parse(string output)
    {
        var lines = new List<BlameLine>();
        var texts = new List<string>();
        var commits = new Dictionary<string, Draft>(StringComparer.Ordinal);
        Draft? current = null;
        var (orig, final) = (0, 0);

        foreach (var raw in output.Split('\n'))
        {
            if (raw.StartsWith('\t'))
            {
                lines.Add(new BlameLine(final, current?.Id ?? throw new FormatException("Unexpected git blame output."), orig));
                texts.Add(raw[1..].TrimEnd('\r'));
                current = null;
            }
            else if (current is null && raw.Length > 0)
            {
                var header = raw.Split(' ');
                current = commits.TryGetValue(header[0], out var known) ? known : commits[header[0]] = new Draft(header[0]);
                orig = Number(header, 1);
                final = Number(header, 2);
            }
            else if (current is not null)
            {
                current.Read(raw);
            }
        }

        var built = commits.ToDictionary(pair => pair.Key, pair => pair.Value.Build(), StringComparer.Ordinal);
        return new BlameFile(BlameFileKind.Text, lines, built, string.Join('\n', texts)) { LineCount = lines.Count };
    }

    private static int Number(string[] header, int index) =>
        header.Length > index && int.TryParse(header[index], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new FormatException("Unexpected git blame output.");

    /// <summary>A commit's details as they arrive, once per commit.</summary>
    private sealed class Draft(string id)
    {
        private readonly Dictionary<string, string> _fields = new(StringComparer.Ordinal);

        public string Id { get; } = id;

        public void Read(string line)
        {
            var space = line.IndexOf(' ');
            var key = space < 0 ? line.TrimEnd('\r') : line[..space];
            _fields.TryAdd(key, space < 0 ? string.Empty : line[(space + 1)..].TrimEnd('\r'));
        }

        public BlameCommit Build()
        {
            var previous = _fields.GetValueOrDefault("previous")?.Split(' ', 2);
            return new BlameCommit(
                Id,
                _fields.GetValueOrDefault("author", string.Empty),
                Time(),
                _fields.GetValueOrDefault("summary", string.Empty),
                _fields.GetValueOrDefault("filename", string.Empty))
            {
                PreviousId = previous?.Length == 2 ? previous[0] : null,
                PreviousPath = previous?.Length == 2 ? previous[1] : null,
                IsBoundary = _fields.ContainsKey("boundary")
            };
        }

        // author-time is Unix seconds; author-tz is "+hhmm"/"-hhmm".
        private DateTimeOffset Time()
        {
            var seconds = long.TryParse(_fields.GetValueOrDefault("author-time"), NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : 0;
            var zone = _fields.GetValueOrDefault("author-tz", "+0000");
            var offset = zone.Length == 5 && int.TryParse(zone[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var hhmm)
                ? TimeSpan.FromMinutes((hhmm / 100 * 60 + hhmm % 100) * (zone[0] == '-' ? -1 : 1))
                : TimeSpan.Zero;
            return DateTimeOffset.FromUnixTimeSeconds(seconds).ToOffset(offset);
        }
    }
}
