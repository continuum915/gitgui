using GitGui.Application.Abstractions;
using GitGui.Domain.Identity;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Reads <c>~/.ssh/config</c> from the home the ssh Git uses sees: <c>HOME</c>, else <c>USERPROFILE</c> (Git for Windows
/// sets HOME that way when it is unset). Only the text is read; a missing or unreadable file means no hosts.
/// </summary>
public sealed class SshConfigReader : ISshConfigReader
{
    private readonly IdentityEnvironment _environment;

    public SshConfigReader(IdentityEnvironment? environment = null)
    {
        _environment = environment ?? IdentityEnvironment.Inherited;
    }

    public IReadOnlyList<SshConfigHost> ReadHosts()
    {
        if ((_environment.Get("HOME") ?? _environment.Get("USERPROFILE")) is not { } home)
        {
            return [];
        }

        try
        {
            var path = Path.Combine(home, ".ssh", "config");
            return File.Exists(path) ? SshConfigHosts.Parse(File.ReadAllText(path)) : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
