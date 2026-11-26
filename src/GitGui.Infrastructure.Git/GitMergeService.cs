using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Previews and runs merges into HEAD. Results are read from the repository's state (HEAD, MERGE_HEAD, SQUASH_MSG,
/// unmerged entries, the stash ref) rather than Git's text, so they do not depend on Git's language.
/// </summary>
public sealed class GitMergeService : IGitMergeService
{
    private readonly IGitProcessRunner _processRunner;

    public GitMergeService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<MergePreview> PreviewAsync(
        string repositoryPath,
        string sourceRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var git = new Session(this, repositoryPath, executable, cancellationToken);
        var (head, source) = await ResolveAsync(git, sourceRef);
        var argument = await SourceArgumentAsync(git, sourceRef);
        var commits = new MergeCommits(head, source);
        if (await git.IsAncestorAsync(source, head))
        {
            return new MergePreview(MergePreviewKind.UpToDate, 0, [], commits, argument);
        }

        var count = await git.CountAsync(head, source);
        MergePreview Preview(MergePreviewKind kind, IReadOnlyList<string>? paths = null) =>
            new(kind, count, paths ?? [], commits, argument);

        if (await git.IsAncestorAsync(head, source))
        {
            return Preview(MergePreviewKind.FastForward);
        }

        if ((await git.RunAsync(["merge-base", head, source])).ExitCode != 0)
        {
            return Preview(MergePreviewKind.Unrelated);
        }

        if (!GitMergeSupport.CanPreviewConflicts(executable.Version))
        {
            return Preview(MergePreviewKind.Unknown);
        }

        var tree = await git.RunAsync(["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", head, source]);
        return tree.ExitCode switch
        {
            0 => Preview(MergePreviewKind.Clean),
            1 => Preview(MergePreviewKind.Conflicts, MergeText.ConflictPaths(tree.StandardOutput)),
            _ => Preview(MergePreviewKind.Unknown)
        };
    }

    public async Task<MergeCommits> ReadCommitsAsync(
        string repositoryPath,
        string sourceRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var (head, source) = await ResolveAsync(new Session(this, repositoryPath, executable, cancellationToken), sourceRef);
        return new MergeCommits(head, source);
    }

    public async Task<MergeResult> MergeAsync(
        string repositoryPath,
        MergeRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var git = new Session(this, repositoryPath, executable, cancellationToken);
        var (before, _) = await ResolveAsync(git, request.SourceRef);
        var stashBefore = await git.CommitIdAsync("refs/stash");

        var arguments = MergeCommand.Arguments(
            request,
            GitMergeSupport.CanAutostash(executable.Version),
            await SourceArgumentAsync(git, request.SourceRef));
        var result = await git.RunAsync(arguments);

        // A merge that conflicts keeps its autostash aside (MERGE_AUTOSTASH), so a new stash entry means the merge itself
        // finished and restoring the stashed changes conflicted: Git exits 0, stores the stash and leaves those paths unmerged.
        var conflicts = await git.UnmergedPathsAsync();
        var autostashConflicted = request.AutoStash && await git.CommitIdAsync("refs/stash") != stashBefore;
        if (conflicts.Count > 0 && !autostashConflicted)
        {
            return new MergeResult(MergeOutcome.Conflicted, conflicts);
        }

        if (await git.CommitIdAsync("MERGE_HEAD") is not null)
        {
            return new MergeResult(MergeOutcome.Stopped, [], autostashConflicted);
        }

        var after = await git.CommitIdAsync("HEAD");
        if (result.ExitCode != 0 && after == before && !autostashConflicted)
        {
            throw MergeText.Refusal(result);
        }

        var outcome = request.Mode == MergeMode.Squash
            ? await git.GitPathExistsAsync("SQUASH_MSG") ? MergeOutcome.Squashed : MergeOutcome.UpToDate
            : await MovedAsync(git, before, after);
        return new MergeResult(outcome, conflicts, autostashConflicted);
    }

    public async Task AbortAsync(
        string repositoryPath,
        GitOperationKind kind,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (kind == GitOperationKind.None)
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "There is no operation to abort.");
        }

        var git = new Session(this, repositoryPath, executable, cancellationToken);
        var result = await git.RunAsync([kind.Noun(), "--abort"]);
        result.EnsureSuccess($"Git could not abort the {kind.Noun()}. Nothing was changed; see the details.");
    }

    public async Task<string?> ReadMergeMessageAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var git = new Session(this, repositoryPath, executable, cancellationToken);
        foreach (var name in new[] { "MERGE_MSG", "SQUASH_MSG" })
        {
            var path = await git.GitPathAsync(name);
            if (path is not null && File.Exists(path))
            {
                var configured = await git.RunAsync(["config", "--get", "core.commentChar"]);
                var text = await File.ReadAllTextAsync(path, cancellationToken);
                return MergeText.WithoutComments(text, MergeText.CommentChar(configured.StandardOutput));
            }
        }

        return null;
    }

    private static async Task<(string Head, string Source)> ResolveAsync(Session git, string sourceRef)
    {
        // A ref starting with '-' would be read as an option by rev-parse (--end-of-options needs Git 2.24).
        if (sourceRef.Length == 0 || sourceRef.StartsWith('-'))
        {
            throw new ArgumentException("The merge source must be a ref name such as refs/heads/main.", nameof(sourceRef));
        }

        var head = await git.CommitIdAsync("HEAD")
            ?? throw new GitCommandException("This branch has no commits yet, so there is nothing to merge into.", Empty, isRefusal: true);
        var source = await git.CommitIdAsync(sourceRef)
            ?? throw new GitCommandException($"{sourceRef} no longer names a commit. Refresh and choose again.", Empty, isRefusal: true);
        return (head, source);
    }

    /// <summary>The short name when it resolves to exactly <paramref name="sourceRef"/> (no tag or other ref shadows it), else the full ref.</summary>
    private static async Task<string> SourceArgumentAsync(Session git, string sourceRef)
    {
        if (MergeCommand.ShortName(sourceRef) is not { } name)
        {
            return sourceRef;
        }

        var resolved = await git.RunAsync(["rev-parse", "--verify", "--quiet", "--symbolic-full-name", name]);
        return resolved.ExitCode == 0 && resolved.StandardOutput.Trim() == sourceRef ? name : sourceRef;
    }

    private static async Task<MergeOutcome> MovedAsync(Session git, string before, string? after)
    {
        if (after == before)
        {
            return MergeOutcome.UpToDate;
        }

        return await git.CommitIdAsync("HEAD^2") is null ? MergeOutcome.FastForwarded : MergeOutcome.Committed;
    }

    private static GitCommandResult Empty { get; } = new(1, string.Empty, string.Empty);

    /// <summary>The repository, executable and token of one call, so the small reads below stay one-liners.</summary>
    private sealed class Session(GitMergeService owner, string root, GitExecutableInfo executable, CancellationToken token)
    {
        public Task<GitCommandResult> RunAsync(IReadOnlyList<string> arguments) =>
            owner._processRunner.RunAsync(executable.ExecutablePath, root, arguments, token);

        public async Task<string?> CommitIdAsync(string name)
        {
            var result = await RunAsync(["rev-parse", "--verify", "--quiet", name + "^{commit}"]);
            return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
        }

        public async Task<bool> IsAncestorAsync(string ancestor, string descendant)
        {
            var result = await RunAsync(["merge-base", "--is-ancestor", ancestor, descendant]);
            return result.ExitCode switch
            {
                0 => true,
                1 => false,
                _ => throw new GitCommandException("Git could not compare the branches.", result)
            };
        }

        public async Task<int> CountAsync(string head, string source)
        {
            var result = await RunAsync(["rev-list", "--count", $"{head}..{source}"]);
            result.EnsureSuccess("Git could not count the commits to merge.");
            return int.Parse(result.StandardOutput.Trim(), System.Globalization.CultureInfo.InvariantCulture);
        }

        public async Task<IReadOnlyList<string>> UnmergedPathsAsync()
        {
            var result = await RunAsync(["diff", "--name-only", "--diff-filter=U", "-z"]);
            return result.ExitCode == 0
                ? result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList()
                : [];
        }

        public async Task<string?> GitPathAsync(string name)
        {
            var result = await RunAsync(["rev-parse", "--git-path", name]);
            return result.ExitCode == 0 ? Path.GetFullPath(result.StandardOutput.Trim(), root) : null;
        }

        public async Task<bool> GitPathExistsAsync(string name) => await GitPathAsync(name) is { } path && File.Exists(path);
    }
}
