namespace GitGui.Domain.Identity;

/// <summary>
/// Who a repository commits and pushes as: the author, and each remote with how it
/// authenticates. Git never checks that the two halves agree.
/// </summary>
/// <param name="Ssh">The ssh Git runs for SSH remotes, or null when the repository has none.</param>
public sealed record RepositoryIdentity(GitAuthor Author, IReadOnlyList<RemoteIdentity> Remotes, SshProgram? Ssh);

/// <summary><c>user.name</c> and <c>user.email</c> with their scopes; either may be unset.</summary>
public sealed record GitAuthor(ConfigValue? Name, ConfigValue? Email);

/// <summary>
/// A remote and its push credentials. <see cref="Url"/> is the URL Git pushes to (after <c>pushurl</c> and
/// <c>insteadOf</c>). For SSH, <see cref="Ssh"/> is what the host resolves to, or null with <see cref="SshProblem"/>
/// saying why; for HTTPS, <see cref="Https"/> names the helper and the matching stored logins.
/// </summary>
public sealed record RemoteIdentity(string Name, RemoteUrl Url, SshResolution? Ssh, string? SshProblem, HttpsLogin? Https);

/// <summary>The credential helper for an HTTPS remote, and the user names of the stored logins that match it.</summary>
public sealed record HttpsLogin(string? CredentialHelper, bool UseHttpPath, IReadOnlyList<string> StoredUserNames);

/// <summary>Where Git's choice of ssh comes from, in the order Git checks.</summary>
public enum SshSource
{
    /// <summary>The <c>core.sshCommand</c> setting.</summary>
    CoreSshCommand,

    /// <summary>The <c>GIT_SSH_COMMAND</c> environment variable.</summary>
    GitSshCommand,

    /// <summary>The <c>GIT_SSH</c> environment variable (a program, no arguments).</summary>
    GitSsh,

    /// <summary>The ssh that ships with Git (Git for Windows: <c>usr\bin\ssh.exe</c>), or <c>ssh</c> on the path.</summary>
    Default,
}

/// <summary>The ssh program Git runs and the arguments it starts with (from a command such as <c>ssh -F cfg</c>).</summary>
public sealed record SshProgram(string Program, IReadOnlyList<string> Arguments, SshSource Source);
