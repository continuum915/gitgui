using System.Text;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Finds and appends to the ignore files Git reads. <c>.gitignore</c> sits at the worktree root; the clone's exclude
/// file is wherever <c>git rev-parse --git-path info/exclude</c> says (a linked worktree shares the main repository's);
/// the global file is <c>core.excludesFile</c> from the global config, else Git's default,
/// <c>$XDG_CONFIG_HOME/git/ignore</c> or <c>~/.config/git/ignore</c>. Git's config is never changed.
/// </summary>
public sealed class GitIgnoreService : IGitIgnoreService
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private readonly IGitProcessRunner _runner;
    private readonly IdentityEnvironment _environment;

    /// <param name="environment">What Git sees and where home is: tests point HOME, XDG_CONFIG_HOME and the global config at temporary folders.</param>
    public GitIgnoreService(IGitProcessRunner runner, IdentityEnvironment environment)
    {
        _runner = runner;
        _environment = environment;
    }

    public async Task<string> LocateAsync(string repositoryPath, IgnoreDestination destination, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        destination switch
        {
            IgnoreDestination.Clone => await GitPathAsync(repositoryPath, executable, cancellationToken),
            IgnoreDestination.Global => await GlobalAsync(repositoryPath, executable, cancellationToken),
            _ => Path.Combine(repositoryPath, ".gitignore")
        };

    public async Task<int> AppendAsync(string repositoryPath, IgnoreDestination destination, IReadOnlyList<string> lines, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var path = await LocateAsync(repositoryPath, destination, executable, cancellationToken);
        var existing = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : string.Empty;
        var (text, added) = IgnoreFileText.Append(existing, lines);
        if (added > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, text, Utf8, cancellationToken);
        }

        return added;
    }

    private async Task<string> GitPathAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["rev-parse", "--git-path", "info/exclude"], cancellationToken);
        result.EnsureSuccess("Git could not say where this clone's exclude file is.");
        return Path.GetFullPath(result.StandardOutput.Trim(), repositoryPath);
    }

    // Exit 1 means core.excludesFile is not set in the global config.
    private async Task<string> GlobalAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["config", "--global", "--type=path", "--get", "core.excludesFile"], cancellationToken);
        if (result.ExitCode == 0 && result.StandardOutput.Trim() is { Length: > 0 } configured)
        {
            return Path.GetFullPath(configured, repositoryPath);
        }

        if (result.ExitCode != 1)
        {
            result.EnsureSuccess("Git could not read core.excludesFile.");
        }

        var config = _environment.Get("XDG_CONFIG_HOME")
            ?? Path.Combine(_environment.Get("HOME") ?? _environment.Get("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(config, "git", "ignore");
    }

    private Task<GitCommandResult> RunAsync(string repositoryPath, GitExecutableInfo executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunWithEnvironmentAsync(executable.ExecutablePath, repositoryPath, arguments, _environment.Overrides, cancellationToken);
}
