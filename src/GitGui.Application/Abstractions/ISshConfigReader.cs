using GitGui.Domain.Identity;

namespace GitGui.Application.Abstractions;

/// <summary>
/// The <c>Host</c> aliases in the user's <c>~/.ssh/config</c> and the key files each names, for identity detection. Key
/// files are named, never opened. Empty when there is no config or it cannot be read.
/// </summary>
public interface ISshConfigReader
{
    IReadOnlyList<SshConfigHost> ReadHosts();
}
