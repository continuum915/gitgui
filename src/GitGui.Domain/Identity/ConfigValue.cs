namespace GitGui.Domain.Identity;

/// <summary>Where a config value is set, as <c>git config --show-scope</c> names it.</summary>
public enum ConfigScope
{
    Unknown,
    System,
    Global,
    Local,
    Worktree,
    Command,
}

/// <summary>The scope and the origin of a config value: a file path (an <c>includeIf</c> file keeps its own path), or
/// Git's own description for other origins ("command line:").</summary>
public sealed record ConfigOrigin(ConfigScope Scope, string File);

/// <summary>A config value with where it comes from.</summary>
public sealed record ConfigValue(string Value, ConfigOrigin Origin)
{
    /// <summary>
    /// Reads <c>git config --show-scope --show-origin --get</c> output: scope, origin and value separated by tabs
    /// (<c>local	file:.git/config	hubot</c>). Null for empty output (the key is not set).
    /// Git before 2.26 has no <c>--show-scope</c>: with <paramref name="withScope"/> false the output is origin and value,
    /// and the scope is unknown.
    /// </summary>
    public static ConfigValue? Parse(string output, bool withScope = true)
    {
        var line = output.TrimEnd('\r', '\n');
        var count = withScope ? 3 : 2;
        var parts = line.Split('\t', count);
        if (parts.Length < count)
        {
            return null;
        }

        return withScope
            ? new ConfigValue(parts[2], new ConfigOrigin(ScopeOf(parts[0]), FileOf(parts[1])))
            : new ConfigValue(parts[1], new ConfigOrigin(ConfigScope.Unknown, FileOf(parts[0])));
    }

    private static ConfigScope ScopeOf(string text) => text switch
    {
        "system" => ConfigScope.System,
        "global" => ConfigScope.Global,
        "local" => ConfigScope.Local,
        "worktree" => ConfigScope.Worktree,
        "command" => ConfigScope.Command,
        _ => ConfigScope.Unknown,
    };

    // "file:<path>", where Git quotes a path with unusual characters C-style ("file:\"C:/odd \\\"name\\\"\"").
    private static string FileOf(string origin)
    {
        const string Prefix = "file:";
        if (!origin.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return origin;
        }

        var path = origin[Prefix.Length..];
        return path.Length >= 2 && path[0] == '"' && path[^1] == '"' ? Unquote(path[1..^1]) : path;
    }

    private static string Unquote(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            builder.Append(text[i] == '\\' && i + 1 < text.Length ? text[++i] : text[i]);
        }

        return builder.ToString();
    }
}
