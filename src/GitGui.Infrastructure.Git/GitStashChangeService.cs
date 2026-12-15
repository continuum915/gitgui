using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitStashChangeService : IGitStashChangeService
{
    private static readonly string[] OverwriteMarkers = ["would be overwritten", "already exists, no checkout"];

    private readonly IGitProcessRunner _processRunner;

    public GitStashChangeService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task PushAsync(
        string repositoryPath,
        string? message,
        bool includeUntracked,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var before = await TopAsync(repositoryPath, executable, cancellationToken);

        List<string> arguments = ["stash", "push"];
        if (includeUntracked)
        {
            arguments.Add("--include-untracked");
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            // -m takes the next argument as its value, even one starting with '-'.
            arguments.AddRange(["-m", message.Trim()]);
        }

        var result = await RunAsync(repositoryPath, executable, arguments, cancellationToken);
        result.EnsureSuccess("Git could not stash the changes. Nothing was changed.");

        // "No local changes to save" exits 0; the stash ref not moving is the language-independent sign.
        if (await TopAsync(repositoryPath, executable, cancellationToken) == before)
        {
            throw new GitCommandException("There was nothing to stash, so nothing was changed.", result, isRefusal: true);
        }
    }

    public async Task<GitStashApplyResult> ApplyAsync(
        string repositoryPath,
        int index,
        bool drop,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(repositoryPath, executable, ["stash", drop ? "pop" : "apply", Ref(index)], cancellationToken);
        return await ResultAsync(repositoryPath, executable, result, cancellationToken);
    }

    public async Task<GitStashReapply> ReapplyAsync(
        string repositoryPath,
        bool drop,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        string verb = drop ? "pop" : "apply";
        var result = await RunAsync(repositoryPath, executable, ["stash", verb, "--index", Ref(0)], cancellationToken);
        if (result.ExitCode == 0 || await HasUnmergedAsync(repositoryPath, executable, cancellationToken))
        {
            return new(await ResultAsync(repositoryPath, executable, result, cancellationToken), IndexKept: true);
        }

        // "Conflicts in index. Try without --index." changes nothing (exit 128); so does any other refusal, which the plain
        // apply then reports in its own words.
        var plain = await RunAsync(repositoryPath, executable, ["stash", verb, Ref(0)], cancellationToken);
        return new(await ResultAsync(repositoryPath, executable, plain, cancellationToken), IndexKept: false);
    }

    private async Task<GitStashApplyResult> ResultAsync(string repositoryPath, GitExecutableInfo executable, GitCommandResult result, CancellationToken cancellationToken)
    {
        if (result.ExitCode == 0)
        {
            return GitStashApplyResult.Clean;
        }

        // Unmerged entries mean Git applied the stash with conflicts (and kept it); this does not depend on Git's language.
        if (await HasUnmergedAsync(repositoryPath, executable, cancellationToken))
        {
            return GitStashApplyResult.Conflicts;
        }

        var text = result.StandardError + "\n" + result.StandardOutput;
        if (OverwriteMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase)))
        {
            throw new GitCommandException(
                "Restoring was refused: it would overwrite changes in your working tree. Commit, stash or discard them first. Nothing was changed.",
                result,
                isRefusal: true);
        }

        throw new GitCommandException("Git could not restore the stash. The stash was kept; see the details.", result);
    }

    private async Task<bool> HasUnmergedAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var unmerged = await RunAsync(repositoryPath, executable, ["ls-files", "--unmerged"], cancellationToken);
        return unmerged.ExitCode == 0 && unmerged.StandardOutput.Trim().Length > 0;
    }

    public async Task DropAsync(
        string repositoryPath,
        int index,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(repositoryPath, executable, ["stash", "drop", Ref(index)], cancellationToken);
        result.EnsureSuccess("Git could not drop the stash. Nothing was changed.");
    }

    private static string Ref(int index) =>
        index >= 0 ? $"stash@{{{index}}}" : throw new ArgumentOutOfRangeException(nameof(index), "A stash index is never negative.");

    private async Task<string?> TopAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "--quiet", "refs/stash"], cancellationToken);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
}
