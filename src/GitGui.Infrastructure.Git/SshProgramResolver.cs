using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Finds the ssh Git runs, in Git's order: <c>core.sshCommand</c>, <c>GIT_SSH_COMMAND</c>, <c>GIT_SSH</c>, else the
/// ssh that ships with Git. Not the first ssh on the app's PATH: Windows OpenSSH may come first and is a different
/// program with its own configuration handling.
/// </summary>
internal sealed class SshProgramResolver
{
    private readonly IGitProcessRunner _runner;
    private readonly IdentityEnvironment _environment;

    public SshProgramResolver(IGitProcessRunner runner, IdentityEnvironment environment)
    {
        _runner = runner;
        _environment = environment;
    }

    public async Task<SshProgram> ResolveAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var configured = await _runner.RunWithEnvironmentAsync(
            executable.ExecutablePath, repositoryPath, ["config", "--get", "core.sshCommand"], _environment.Overrides, cancellationToken);
        if (configured.ExitCode == 0 && configured.StandardOutput.Trim() is { Length: > 0 } command)
        {
            return FromCommand(command, SshSource.CoreSshCommand, executable);
        }

        if (_environment.Get("GIT_SSH_COMMAND") is { } fromEnvironment)
        {
            return FromCommand(fromEnvironment, SshSource.GitSshCommand, executable);
        }

        return _environment.Get("GIT_SSH") is { } program
            ? new SshProgram(program, [], SshSource.GitSsh)
            : new SshProgram(NextToGit(executable.ExecutablePath) ?? "ssh", [], SshSource.Default);
    }

    /// <summary>
    /// Git for Windows keeps git.exe in <c>cmd</c>, <c>bin</c> or <c>mingw64\bin</c> and its ssh in <c>usr\bin</c>.
    /// Null elsewhere (other platforms use the ssh on the path).
    /// </summary>
    public static string? NextToGit(string gitPath)
    {
        if (!OperatingSystem.IsWindows() || !Path.IsPathRooted(gitPath))
        {
            return null;
        }

        var folder = Path.GetDirectoryName(gitPath);
        for (var level = 0; level < 3 && folder is not null; level++)
        {
            var candidate = Path.Combine(folder, "usr", "bin", "ssh.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            folder = Path.GetDirectoryName(folder);
        }

        return null;
    }

    // Git runs the command through its shell, whose PATH starts with Git's own usr\bin on Windows: a bare "ssh" there
    // is Git's ssh.
    private static SshProgram FromCommand(string command, SshSource source, GitExecutableInfo executable)
    {
        var words = SshCommands.Split(command);
        if (words.Count == 0)
        {
            return new SshProgram(NextToGit(executable.ExecutablePath) ?? "ssh", [], source);
        }

        var program = words[0] is "ssh" or "ssh.exe" ? NextToGit(executable.ExecutablePath) ?? words[0] : words[0];
        return new SshProgram(program, [.. words.Skip(1)], source);
    }
}
