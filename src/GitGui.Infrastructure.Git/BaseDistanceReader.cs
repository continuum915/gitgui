using System.Globalization;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Finds the base (a remote's default branch, else a local main or master) and counts each branch against it: one
/// <c>for-each-ref %(ahead-behind:…)</c> on Git 2.41 and newer, otherwise one <c>rev-list --left-right --count</c> per branch.
/// Counts use local refs only, so a remote base is as of the last fetch.
/// </summary>
internal sealed class BaseDistanceReader(IGitProcessRunner processRunner)
{
    private const string Heads = "refs/heads/";
    private static readonly string[] LocalBases = ["main", "master"];

    public async Task<GitBaseDistances?> ReadAsync(string repositoryPath, string? mainBranch, IReadOnlyList<string> branches, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        if (await FindBaseAsync(repositoryPath, mainBranch, executable, cancellationToken) is not { } found)
        {
            return null;
        }

        var wanted = branches.Where(IsBranchName).Distinct(StringComparer.Ordinal).ToArray();
        var counts = GitBaseDistance.CanCountInOneCall(executable.Version)
            ? await CountInOneCallAsync(repositoryPath, found, wanted, executable, cancellationToken)
            : await CountEachAsync(repositoryPath, found, wanted, executable, cancellationToken);
        return new GitBaseDistances(found, counts);
    }

    // origin's default branch, then the default branch of the remote the main worktree's branch tracks, then a local main or master.
    private async Task<GitBase?> FindBaseAsync(string repositoryPath, string? mainBranch, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        foreach (var remote in new[] { "origin", await TrackedRemoteAsync(repositoryPath, mainBranch, executable, cancellationToken) }.OfType<string>().Distinct())
        {
            if (await RemoteHeadAsync(repositoryPath, remote, executable, cancellationToken) is { } found)
            {
                return found;
            }
        }

        return await LocalBaseAsync(repositoryPath, executable, cancellationToken);
    }

    // The remote the main worktree's branch tracks ("team"), or null; "." means a local upstream.
    private async Task<string?> TrackedRemoteAsync(string repositoryPath, string? mainBranch, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        if (!IsBranchName(mainBranch))
        {
            return null;
        }

        var configured = await RunAsync(repositoryPath, executable, ["config", "--get", $"branch.{mainBranch}.remote"], cancellationToken);
        var remote = configured.StandardOutput.Trim();
        return configured.ExitCode == 0 && remote != "." && IsBranchName(remote) ? remote : null;
    }

    // refs/remotes/<remote>/HEAD, which a clone or "git remote set-head" sets.
    private async Task<GitBase?> RemoteHeadAsync(string repositoryPath, string remote, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var prefix = $"refs/remotes/{remote}/";
        var head = await RunAsync(repositoryPath, executable, ["symbolic-ref", "--quiet", prefix + "HEAD"], cancellationToken);
        var target = head.StandardOutput.Trim();
        return head.ExitCode == 0 && target.StartsWith(prefix, StringComparison.Ordinal) && target.Length > prefix.Length
            ? new GitBase(target, $"{remote}/{target[prefix.Length..]}", target[prefix.Length..])
            : null;
    }

    private async Task<GitBase?> LocalBaseAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        foreach (var name in LocalBases)
        {
            var local = await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "--quiet", $"{Heads}{name}^{{commit}}"], cancellationToken);
            if (local.ExitCode == 0)
            {
                return new GitBase(Heads + name, name, name);
            }
        }

        return null;
    }

    // "<ref>\x1f<ahead> <behind>" per local branch; ahead is the branch's own commits.
    private async Task<IReadOnlyDictionary<string, GitBaseDistance>> CountInOneCallAsync(string repositoryPath, GitBase found, string[] wanted, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["for-each-ref", $"--format=%(refname)%1f%(ahead-behind:{found.Ref})", "refs/heads"], cancellationToken);
        result.EnsureSuccess("Unable to compare the branches with " + found.Name + ".");
        var counts = new Dictionary<string, GitBaseDistance>(StringComparer.Ordinal);
        foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split('\x1f');
            if (fields is [var reference, var pair] && reference.StartsWith(Heads, StringComparison.Ordinal)
                && wanted.Contains(reference[Heads.Length..]) && Pair(pair) is (var ahead, var behind))
            {
                counts[reference[Heads.Length..]] = new GitBaseDistance(ahead, behind);
            }
        }

        return counts;
    }

    // "<behind>\t<ahead>": the left side of base...branch is the base's own commits. A branch that cannot be read is left out.
    private async Task<IReadOnlyDictionary<string, GitBaseDistance>> CountEachAsync(string repositoryPath, GitBase found, string[] wanted, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, GitBaseDistance>(StringComparer.Ordinal);
        foreach (var branch in wanted)
        {
            var result = await RunAsync(repositoryPath, executable, ["rev-list", "--left-right", "--count", $"{found.Ref}...{Heads}{branch}", "--"], cancellationToken);
            if (result.ExitCode == 0 && Pair(result.StandardOutput) is (var behind, var ahead))
            {
                counts[branch] = new GitBaseDistance(ahead, behind);
            }
        }

        return counts;
    }

    private static (int First, int Second)? Pair(string text) =>
        text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var first, var second]
        && int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var a)
        && int.TryParse(second, NumberStyles.None, CultureInfo.InvariantCulture, out var b)
            ? (a, b)
            : null;

    private static bool IsBranchName(string? name) => !string.IsNullOrWhiteSpace(name) && !name.StartsWith('-');

    private Task<GitCommandResult> RunAsync(string workingDirectory, GitExecutableInfo executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        processRunner.RunAsync(executable.ExecutablePath, workingDirectory, arguments, cancellationToken);
}
