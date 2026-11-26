using GitGui.Infrastructure.Platform;

namespace GitGui.UnitTests.Identity;

/// <summary>
/// The Credential Manager reader against this machine's store. It asserts only the shape
/// of what comes back (every entry is a Git target with a user name) and never prints a name; secrets are never read.
/// </summary>
public sealed class StoredLoginReaderTests
{
    [Fact]
    public void Every_entry_read_is_a_git_target_with_a_user_name()
    {
        var logins = new StoredLoginReader().Read();

        Assert.All(logins, login =>
        {
            Assert.StartsWith("git:", login.Target, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(login.UserName);
        });
    }
}
