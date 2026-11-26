namespace GitGui.Domain.Identity;

/// <summary>A <c>Host</c> alias in <c>~/.ssh/config</c> and the key files its block names (never opened).</summary>
public sealed record SshConfigHost(string Alias, IReadOnlyList<string> IdentityFiles);

/// <summary>
/// Reads the <c>Host</c> blocks of an OpenSSH client config for identity detection: each alias without wildcards and the
/// <c>IdentityFile</c> lines under it. <c>Match</c> blocks and <c>Include</c> files are not followed; <c>ssh -G</c>
/// still resolves each alias with the full rules.
/// </summary>
public static class SshConfigHosts
{
    public static IReadOnlyList<SshConfigHost> Parse(string text)
    {
        var hosts = new List<(string Alias, List<string> Files)>();
        var current = new List<(string Alias, List<string> Files)>();
        foreach (var (keyword, value) in Lines(text))
        {
            if (keyword.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                current = [.. value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Where(IsAlias).Select(alias => Entry(hosts, alias))];
            }
            else if (keyword.Equals("Match", StringComparison.OrdinalIgnoreCase))
            {
                current = [];
            }
            else if (keyword.Equals("IdentityFile", StringComparison.OrdinalIgnoreCase))
            {
                current.ForEach(host => host.Files.Add(value.Trim('"')));
            }
        }

        return [.. hosts.Select(host => new SshConfigHost(host.Alias, host.Files))];
    }

    // "Keyword value", "Keyword=value" or "Keyword = value"; comments and blank lines skipped.
    private static IEnumerable<(string Keyword, string Value)> Lines(string text) =>
        text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split([' ', '\t', '='], 2, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2)
            .Select(parts => (parts[0], parts[1].TrimStart(' ', '\t', '=').Trim()));

    private static bool IsAlias(string pattern) => pattern.IndexOfAny(['*', '?', '!']) < 0;

    private static (string Alias, List<string> Files) Entry(List<(string Alias, List<string> Files)> hosts, string alias)
    {
        var existing = hosts.FindIndex(host => host.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            return hosts[existing];
        }

        var entry = (alias, new List<string>());
        hosts.Add(entry);
        return entry;
    }
}
