using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitRemoteService : IGitRemoteService
{
    private readonly IGitProcessRunner _processRunner;

    public GitRemoteService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<IReadOnlyList<string>> ListRemotesAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(repositoryPath, executable, ["remote"], cancellationToken);
        result.EnsureSuccess("Unable to list the remotes.");
        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();
    }

    public async Task<int> FetchAsync(
        string repositoryPath,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var before = await RemoteRefsAsync(repositoryPath, executable, cancellationToken);
        await FetchAsyncAs("Fetch", repositoryPath, progress, executable, cancellationToken);
        var after = await RemoteRefsAsync(repositoryPath, executable, cancellationToken);
        return after.Count(pair => !before.TryGetValue(pair.Key, out var id) || id != pair.Value);
    }

    // Remote-tracking branches and their commits, to count what a fetch changed (works on every supported Git).
    private async Task<Dictionary<string, string>> RemoteRefsAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["for-each-ref", "--format=%(refname) %(objectname)", "refs/remotes"], cancellationToken);
        result.EnsureSuccess("Unable to read the remote-tracking branches.");
        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', 2))
            .Where(parts => parts.Length == 2 && !parts[0].EndsWith("/HEAD", StringComparison.Ordinal))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
    }

    public async Task<bool> PullFastForwardAsync(
        string repositoryPath,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        await FetchAsyncAs("Pull", repositoryPath, progress, executable, cancellationToken);
        var before = await HeadAsync(repositoryPath, executable, cancellationToken);

        // Git prints "Updating files" only after 2 s, so the step is announced as it starts: from here a cancel can leave
        // the working tree half-written. Not when the upstream is already in HEAD (nothing to write).
        if (progress is not null && !await UpstreamInHeadAsync(repositoryPath, executable, cancellationToken))
        {
            progress.Report(new GitProgress(GitProgressParser.UpdatingYourFiles, null) { ChangesFiles = true });
        }

        // merge --ff-only rather than `git pull --ff-only`: pull.rebase/pull.ff configuration cannot change the strategy.
        // Its "Updating files" (the working tree being rewritten) is reported as "Updating your files" by the parser.
        await RemoteStreaming.RunAsync(
            _processRunner,
            new RemoteRun("Pull", repositoryPath, executable, null, progress),
            ["merge", "--ff-only", "--progress", "--no-edit", "@{upstream}"],
            cancellationToken);

        return before != await HeadAsync(repositoryPath, executable, cancellationToken);
    }

    public Task PushAsync(
        string repositoryPath,
        GitPushTarget target,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        // Full refs on both sides: a branch name can never be read as a tag or an option. No --force, no --no-verify.
        var arguments = new List<string> { "push", "--progress" };
        if (target.SetUpstream)
        {
            arguments.Add("--set-upstream");
        }

        arguments.AddRange([target.Remote, $"refs/heads/{target.LocalBranch}:refs/heads/{target.RemoteBranch}"]);
        return RemoteStreaming.RunAsync(
            _processRunner, new RemoteRun("Push", repositoryPath, executable, target.Remote, progress), arguments, cancellationToken);
    }

    public Task ForcePushAsync(
        string repositoryPath,
        GitForcePush push,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        // GitForcePush.Arguments() starts with "push"; --progress goes straight after it, before the options and refspecs.
        var arguments = push.Arguments();
        return RemoteStreaming.RunAsync(
            _processRunner,
            new RemoteRun("Force push", repositoryPath, executable, push.Target.Remote, progress),
            [arguments[0], "--progress", .. arguments.Skip(1)],
            cancellationToken);
    }

    public Task DeleteRemoteBranchAsync(
        string repositoryPath,
        string remote,
        string name,
        string expectedTip,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (remote.StartsWith('-') || name.StartsWith('-') || expectedTip.Length == 0 || !expectedTip.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("That is not a remote branch and its tip.", nameof(name));
        }

        // The lease names the full remote ref; --delete applies to every refspec, and --end-of-options keeps the remote and
        // the ref from ever being read as options. No --no-verify: the server's hooks decide.
        return RemoteStreaming.RunAsync(
            _processRunner,
            new RemoteRun($"Delete on {remote}", repositoryPath, executable, remote, progress),
            ["push", "--progress", $"--force-with-lease=refs/heads/{name}:{expectedTip}", "--delete", "--end-of-options", remote, $"refs/heads/{name}"],
            cancellationToken);
    }

    public async Task<string?> ReadDefaultBranchAsync(
        string repositoryPath,
        string remote,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var prefix = $"refs/remotes/{remote}/";
        var result = await RunAsync(repositoryPath, executable, ["symbolic-ref", "--quiet", prefix + "HEAD"], cancellationToken);
        var target = result.StandardOutput.Trim();
        return result.ExitCode == 0 && target.StartsWith(prefix, StringComparison.Ordinal) ? target[prefix.Length..] : null;
    }

    public async Task<string?> ReadRefAsync(
        string repositoryPath,
        string refName,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (refName.StartsWith('-'))
        {
            throw new ArgumentException("A ref name never starts with '-'.", nameof(refName));
        }

        var result = await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "--quiet", refName + "^{commit}"], cancellationToken);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    public async Task<(IReadOnlyList<GitCommitSummary> Commits, int Total)> ReadOverwrittenAsync(
        string repositoryPath,
        string remoteRef,
        int limit,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var range = $"HEAD..{remoteRef}";
        var count = await RunAsync(repositoryPath, executable, ["rev-list", "--count", range], cancellationToken);
        count.EnsureSuccess("Unable to compare the branch with its upstream.");
        var log = await RunAsync(repositoryPath, executable, ["log", "-z", $"--max-count={limit}", $"--format={OverwrittenLog.Format}", range], cancellationToken);
        log.EnsureSuccess("Unable to list the commits on the upstream.");
        return (OverwrittenLog.Parse(log.StandardOutput), int.Parse(count.StandardOutput.Trim(), System.Globalization.CultureInfo.InvariantCulture));
    }

    private async Task FetchAsyncAs(
        string operation,
        string repositoryPath,
        IProgress<GitProgress>? progress,
        GitExecutableInfo executable,
        CancellationToken cancellationToken)
    {
        var remote = await FetchRemoteAsync(repositoryPath, executable, cancellationToken);
        await RemoteStreaming.FetchAsync(_processRunner, new RemoteRun(operation, repositoryPath, executable, remote, progress), cancellationToken);
    }

    // The remote a plain `git fetch` uses: the current branch's (from its upstream), otherwise Git's default "origin".
    private async Task<string> FetchRemoteAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["for-each-ref", "--format=%(HEAD)%(upstream:remotename)", "refs/heads"], cancellationToken);
        var current = result.ExitCode == 0
            ? result.StandardOutput.Split('\n', StringSplitOptions.TrimEntries).FirstOrDefault(line => line.StartsWith('*'))
            : null;
        return current is { Length: > 1 } ? current[1..] : "origin";
    }

    private async Task<bool> UpstreamInHeadAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["merge-base", "--is-ancestor", "@{upstream}", "HEAD"], cancellationToken);
        return result.ExitCode == 0;
    }

    private async Task<string> HeadAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "HEAD"], cancellationToken);
        result.EnsureSuccess("Unable to read HEAD.");
        return result.StandardOutput.Trim();
    }

    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
}
