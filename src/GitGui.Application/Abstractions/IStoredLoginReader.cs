using GitGui.Domain.Identity;

namespace GitGui.Application.Abstractions;

/// <summary>
/// The logins the platform's credential store keeps for Git, by target and user name only.
/// Never reads a secret. Empty where the platform cannot tell.
/// </summary>
public interface IStoredLoginReader
{
    IReadOnlyList<StoredLogin> Read();
}
