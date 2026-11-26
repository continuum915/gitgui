namespace GitGui.Application.Remote;

/// <summary>
/// Lock paths as plain text (the application layer uses no System.IO): resolved against the repository root, with
/// <c>.</c> and <c>..</c> folded and forward slashes, so "inside the Git folder" is a prefix check that ".." cannot escape.
/// </summary>
public static class LockFilePath
{
    private static StringComparison Comparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>The absolute, normalized path, or null when it climbs above the drive or share root.</summary>
    public static string? Resolve(string root, string path)
    {
        var text = path.Replace('\\', '/');
        var full = IsRooted(text) ? text : root.Replace('\\', '/').TrimEnd('/') + "/" + text;
        var prefixLength = full.StartsWith("//", StringComparison.Ordinal) ? 2 : full.StartsWith('/') ? 1 : 0;
        var parts = new List<string>();
        foreach (var part in full[prefixLength..].Split('/'))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == "..")
            {
                // The first part is the drive ("C:") or the UNC server: nothing may climb past it.
                if (parts.Count <= (prefixLength == 1 ? 0 : 1))
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return full[..prefixLength] + string.Join('/', parts);
    }

    /// <summary>True when <paramref name="path"/> is strictly inside <paramref name="folder"/> (both resolved).</summary>
    public static bool IsInside(string path, string folder)
    {
        var prefix = folder.TrimEnd('/') + "/";
        return path.Length > prefix.Length && path.StartsWith(prefix, Comparison);
    }

    /// <summary>".git/refs/remotes/origin/main.lock" for a path under the repository root; the whole path otherwise.</summary>
    public static string Shown(string path, string root) =>
        Resolve(root, ".") is { } top && IsInside(path, top) ? path[(top.TrimEnd('/').Length + 1)..] : path;

    private static bool IsRooted(string path) =>
        path.StartsWith('/') || (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '/');
}
