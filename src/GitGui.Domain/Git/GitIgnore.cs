using System.Text;

namespace GitGui.Domain.Git;

/// <summary>Where an ignore pattern is written.</summary>
public enum IgnoreDestination
{
    /// <summary>The repository's root <c>.gitignore</c>: committed and shared with everyone.</summary>
    Repository,

    /// <summary><c>.git/info/exclude</c>: this clone only, never committed.</summary>
    Clone,

    /// <summary>The user's global ignore file (<c>core.excludesFile</c>): every repository on this machine.</summary>
    Global
}

/// <summary>
/// Ignore patterns for changed files. File and folder patterns are anchored to the repository root with a leading
/// <c>/</c> (which also keeps a leading <c>#</c> or <c>!</c> from reading as a comment or negation), and Git's glob
/// characters and trailing spaces are escaped, so a pattern matches exactly the path it was made from.
/// </summary>
public static class IgnorePattern
{
    /// <summary>False for a path an ignore file cannot hold on one line (a line break in a file name).</summary>
    public static bool CanWrite(string path) => path.Length > 0 && path.IndexOfAny(['\r', '\n']) < 0;

    /// <summary><c>/src/tmp/a.log</c>.</summary>
    public static string ForFile(string path) => "/" + Escape(path);

    /// <summary><c>/src/tmp/</c>: the folder and everything in it.</summary>
    public static string ForFolder(string folder) => "/" + Escape(folder.TrimEnd('/')) + "/";

    /// <summary><c>*.log</c> in every folder, or null when the file name has no extension (or is only one, like <c>.env</c>).</summary>
    public static string? ForExtension(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? "*" + Escape(name[dot..]) : null;
    }

    /// <summary>The folder a path is in ("src/tmp"), or null for a file at the root.</summary>
    public static string? FolderOf(string path) => path.LastIndexOf('/') is var slash and > 0 ? path[..slash] : null;

    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length + 4);
        foreach (var character in text)
        {
            if (character is '\\' or '*' or '?' or '[')
            {
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        // Git drops trailing spaces unless each is escaped.
        var spaces = escaped.Length - escaped.ToString().TrimEnd(' ').Length;
        escaped.Length -= spaces;
        return escaped.Append(string.Concat(Enumerable.Repeat("\\ ", spaces))).ToString();
    }
}

/// <summary>Adds lines to the text of an ignore file. Pure: the caller reads and writes the file.</summary>
public static class IgnoreFileText
{
    /// <summary>
    /// <paramref name="existing"/> with the <paramref name="lines"/> it does not already hold appended, in its own line
    /// endings (CRLF when it has any, else LF) and after a line break if it lacked a final one. Empty lines and lines
    /// already present verbatim are skipped.
    /// </summary>
    public static (string Text, int Added) Append(string existing, IReadOnlyList<string> lines)
    {
        var present = existing.Split('\n').Select(line => line.TrimEnd('\r')).ToHashSet(StringComparer.Ordinal);
        var added = lines.Where(line => line.Length > 0 && present.Add(line)).ToArray();
        if (added.Length == 0)
        {
            return (existing, 0);
        }

        var newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var separator = existing.Length > 0 && !existing.EndsWith('\n') ? newline : string.Empty;
        return (existing + separator + string.Join(newline, added) + newline, added.Length);
    }
}
