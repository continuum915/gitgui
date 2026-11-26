using System.Runtime.InteropServices;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitInstallationService : IGitInstallationService
{
    private readonly IGitProcessRunner _processRunner;

    public GitInstallationService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<GitExecutableInfo> ResolveAsync(
        GitInstallationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (TryUseCandidate(request.UserConfiguredGitPath, GitExecutableSourceKind.UserConfigured, out var userConfigured))
        {
            return await CreateExecutableInfoAsync(userConfigured, cancellationToken);
        }

        if (TryUseCandidate(request.BundledGitPath, GitExecutableSourceKind.Bundled, out var bundled))
        {
            return await CreateExecutableInfoAsync(bundled, cancellationToken);
        }

        foreach (var discoveredPath in GetSearchCandidates(request.AdditionalSearchPaths))
        {
            if (!File.Exists(discoveredPath))
            {
                continue;
            }

            return await CreateExecutableInfoAsync(
                new GitExecutableInfo(discoveredPath, "unknown", GitExecutableSourceKind.SystemDiscovered),
                cancellationToken);
        }

        throw new InvalidOperationException(
            "Git could not be resolved from bundled, configured, or discovered system locations.");
    }

    private static bool TryUseCandidate(
        string? path,
        GitExecutableSourceKind sourceKind,
        out GitExecutableInfo executableInfo)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            executableInfo = new GitExecutableInfo(path, "unknown", sourceKind);
            return true;
        }

        executableInfo = null!;
        return false;
    }

    private async Task<GitExecutableInfo> CreateExecutableInfoAsync(
        GitExecutableInfo unresolved,
        CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(
            unresolved.ExecutablePath,
            Environment.CurrentDirectory,
            ["--version"],
            cancellationToken);

        result.EnsureSuccess("Git was found but its version could not be read.");

        var version = result.StandardOutput
            .Replace("git version", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();

        return unresolved with { Version = version };
    }

    private static IEnumerable<string> GetSearchCandidates(IReadOnlyList<string>? additionalSearchPaths)
    {
        if (additionalSearchPaths is not null)
        {
            foreach (var path in additionalSearchPaths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    yield return path;
                }
            }
        }

        foreach (var directory in GetPathDirectories())
        {
            var gitPath = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? Path.Combine(directory, "git.exe")
                : Path.Combine(directory, "git");

            yield return gitPath;
        }
    }

    private static IEnumerable<string> GetPathDirectories()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            yield break;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return directory;
        }
    }
}
