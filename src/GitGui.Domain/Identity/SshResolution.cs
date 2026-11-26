namespace GitGui.Domain.Identity;

/// <summary>
/// What the ssh Git uses makes of a remote's host, from <c>ssh -G</c> (no network): the host alias in the URL
/// (<c>github.com-hubot</c>), the real host, port and user, and the key files it would offer. Key files are only
/// named, never opened.
/// </summary>
public sealed record SshResolution(string HostAlias, string HostName, int Port, string User, SshKeys Keys)
{
    public IReadOnlyList<string> IdentityFiles => Keys.IdentityFiles;

    public bool IdentitiesOnly => Keys.IdentitiesOnly;

    /// <summary>
    /// Reads <c>ssh -G</c> output: one lowercase <c>key value</c> per line; <c>identityfile</c> repeats. Null when the
    /// output has no <c>hostname</c> line (not ssh -G output).
    /// </summary>
    public static SshResolution? Parse(string hostAlias, string output)
    {
        var values = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', 2))
            .Where(parts => parts.Length == 2)
            .ToLookup(parts => parts[0].ToLowerInvariant(), parts => parts[1].Trim());
        var hostName = values["hostname"].FirstOrDefault();
        if (hostName is null)
        {
            return null;
        }

        var port = int.TryParse(values["port"].FirstOrDefault(), out var number) ? number : 22;
        var identitiesOnly = string.Equals(values["identitiesonly"].FirstOrDefault(), "yes", StringComparison.OrdinalIgnoreCase);
        return new SshResolution(hostAlias, hostName, port, values["user"].FirstOrDefault() ?? "", new SshKeys([.. values["identityfile"]], identitiesOnly));
    }
}

/// <summary>What <c>ssh -G</c> made of one host alias: the resolution, or why there is none.</summary>
public sealed record SshHostLookup(SshResolution? Resolution, string? Problem);

/// <summary>The key files ssh would offer, in order, and whether it offers only those (<c>IdentitiesOnly</c>; otherwise
/// an agent's keys are tried too).</summary>
public sealed record SshKeys(IReadOnlyList<string> IdentityFiles, bool IdentitiesOnly);
