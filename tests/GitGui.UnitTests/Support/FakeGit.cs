using GitGui.Application.Abstractions;
using GitGui.Domain.App;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>One controllable fake behind every adapter interface. Hooks let tests gate and fail individual calls.</summary>
internal sealed class FakeGit :
    IGitInstallationService, IGitRepositoryLocator, IGitRepositoryStatusService, IGitIndexService,
    IGitCommitService, IGitDiffService, IGitRemoteService, IGitDiscardService, IGitHunkService, IGitHistoryService, IGitBranchService, IGitBranchChangeService, IAppStateStore, ICommitDraftStore
{
    public FakeGit() => Worktrees = new FakeWorktrees(this);

    /// <summary>The clone's worktrees (its own class: the list and add/remove calls are worktree-specific).</summary>
    public FakeWorktrees Worktrees { get; }

    public List<GitCommitSummary> Log { get; } = new();

    public List<(int Skip, int Take)> LogCalls { get; } = new();

    public Func<CancellationToken, Task>? HistoryHook { get; set; }

    public Exception? HistoryFailure { get; set; }

    public Dictionary<string, GitCommitDetails> Details { get; } = new();

    /// <summary>Commits only on other branches, remote branches or tags: listed with All branches, not with HEAD's history.</summary>
    public List<GitCommitSummary> OtherBranchesLog { get; } = new();

    /// <summary>The query of each log read, in order (alongside <see cref="LogCalls"/>).</summary>
    public List<HistoryQuery> LogQueries { get; } = new();

    public async Task<IReadOnlyList<GitCommitSummary>> GetLogAsync(string repositoryPath, HistoryQuery query, int skip, int take, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        LogCalls.Add((skip, take));
        LogQueries.Add(query);
        await RunHistoryHooksAsync(cancellationToken);
        var listed = query.Branches == HistoryBranches.All ? Log.Concat(OtherBranchesLog).OrderByDescending(commit => commit.AuthorDate) : Log.AsEnumerable();
        return listed.Where(commit => Matches(query, commit)).Skip(skip).Take(take).ToArray();
    }

    /// <summary>Resolves a hex id against <see cref="Log"/> and <see cref="OtherBranchesLog"/>: one commit must start with it.</summary>
    public async Task<string?> ResolveCommitAsync(string repositoryPath, string hexId, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        await RunHistoryHooksAsync(cancellationToken);
        var matches = Log.Concat(OtherBranchesLog).Select(commit => commit.Id).Where(id => id.StartsWith(hexId, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public async Task<GitCommitDetails> GetDetailsAsync(string repositoryPath, string commitId, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        await RunHistoryHooksAsync(cancellationToken);
        return Details[commitId];
    }

    public async Task<GitDiffContent> GetFileDiffAsync(string repositoryPath, string commitId, GitCommitFile file, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        await RunHistoryHooksAsync(cancellationToken);
        return DiffContent;
    }

    // The fake's reading of a query: subject and author contain the words, the author date falls within since/until.
    private static bool Matches(HistoryQuery query, GitCommitSummary commit)
    {
        var day = DateOnly.FromDateTime(commit.AuthorDate.LocalDateTime);
        return (string.IsNullOrWhiteSpace(query.Text) || commit.Subject.Contains(query.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            && (query.Author is null || commit.AuthorName.Contains(query.Author, StringComparison.OrdinalIgnoreCase))
            && (query.Since is not { } since || day >= since)
            && (query.Until is not { } until || day <= until);
    }

    private async Task RunHistoryHooksAsync(CancellationToken token)
    {
        if (HistoryHook is not null)
        {
            await HistoryHook(token);
        }

        if (HistoryFailure is not null)
        {
            throw HistoryFailure;
        }
    }

    public List<GitBranch> Branches { get; } = new();

    public int BranchListCalls { get; private set; }

    public Func<CancellationToken, Task>? BranchHook { get; set; }

    public Exception? BranchFailure { get; set; }

    public async Task<IReadOnlyList<GitBranch>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        BranchListCalls++;
        if (BranchHook is not null)
        {
            await BranchHook(cancellationToken);
        }

        return BranchFailure is not null ? throw BranchFailure : Branches.ToArray();
    }

    public HashSet<string> InvalidBranchNames { get; } = new();

    /// <summary>The paths that differ between HEAD and a target ref or commit, by target ("refs/heads/topic").</summary>
    public Dictionary<string, string[]> Differing { get; } = new();

    public List<string> DifferingCalls { get; } = new();

    public Task<IReadOnlyList<string>> DifferingPathsAsync(string repositoryPath, string target, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DifferingCalls.Add(target);
        return Task.FromResult<IReadOnlyList<string>>(Differing.TryGetValue(target, out var paths) ? paths : []);
    }

    public Task<bool> IsValidNameAsync(string repositoryPath, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(!InvalidBranchNames.Contains(name));

    public List<(string Name, bool Switch)> CreateCalls { get; } = new();

    public Exception? CreateFailure { get; set; }

    public Task CreateAsync(string repositoryPath, string branchName, bool switchToIt, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        CreateCalls.Add((branchName, switchToIt));
        return CreateFailure is not null ? throw CreateFailure : Task.CompletedTask;
    }

    public List<string> DeleteCalls { get; } = new();

    public Exception? DeleteFailure { get; set; }

    public Task DeleteMergedAsync(string repositoryPath, string branchName, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DeleteCalls.Add(branchName);
        if (DeleteFailure is not null)
        {
            throw DeleteFailure;
        }

        Branches.RemoveAll(b => !b.IsRemote && b.Name == branchName);
        return Task.CompletedTask;
    }

    public List<string> ForceDeleteCalls { get; } = new();

    public Exception? ForceDeleteFailure { get; set; }

    public Task ForceDeleteAsync(string repositoryPath, string branchName, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ForceDeleteCalls.Add(branchName);
        if (ForceDeleteFailure is not null)
        {
            throw ForceDeleteFailure;
        }

        Branches.RemoveAll(b => !b.IsRemote && b.Name == branchName);
        return Task.CompletedTask;
    }

    /// <summary>The commits only a branch has, by branch name; a branch not listed has none.</summary>
    public Dictionary<string, GitBranchLoss> Losses { get; } = new();

    public List<(string Name, string TipId)> OnlyHereCalls { get; } = new();

    /// <summary>Runs before the loss read answers (a test can hold the dialog in its loading state).</summary>
    public Func<CancellationToken, Task>? OnlyHereHook { get; set; }

    public Exception? OnlyHereFailure { get; set; }

    public async Task<GitBranchLoss> OnlyHereAsync(string repositoryPath, string name, string tipId, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        OnlyHereCalls.Add((name, tipId));
        if (OnlyHereHook is not null)
        {
            await OnlyHereHook(cancellationToken);
        }

        return OnlyHereFailure is not null ? throw OnlyHereFailure : Losses.GetValueOrDefault(name, GitBranchLoss.None);
    }

    /// <summary>A loss of <paramref name="count"/> commits on <paramref name="name"/>, the newest ten listed.</summary>
    public void LoseOnDelete(string name, int count) =>
        Losses[name] = new GitBranchLoss(
            count,
            Enumerable.Range(1, Math.Min(count, GitBranchLoss.SampleSize))
                .Select(index => new GitCommitSummary($"{index:x2}c0ffee{index:x2}d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6"[..40], LossSubjects[(index - 1) % LossSubjects.Length], "Mara Okafor", DateTimeOffset.Now.AddHours(-index), []))
                .ToList());

    private static readonly string[] LossSubjects =
    [
        "Spike: write audit events to a side table", "Try batching audit inserts", "Sketch the audit event schema",
        "Log the actor on every transfer", "WIP: audit trail query endpoint", "Experiment with event retention",
        "Hash chain for tamper evidence", "Add audit trail feature flag", "Draft the export format", "Measure insert overhead"
    ];

    public List<(string Old, string New, bool CaseOnly)> RenameCalls { get; } = new();

    public Exception? RenameFailure { get; set; }

    /// <summary>Renames the listed local branch (as Git would); the status is left to the test.</summary>
    public Task RenameAsync(string repositoryPath, string oldName, string newName, bool caseOnly, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RenameCalls.Add((oldName, newName, caseOnly));
        if (RenameFailure is not null)
        {
            throw RenameFailure;
        }

        var index = Branches.FindIndex(b => !b.IsRemote && b.Name == oldName);
        if (index >= 0)
        {
            Branches[index] = Branches[index] with { Name = newName, FullRef = "refs/heads/" + newName };
        }

        return Task.CompletedTask;
    }

    public List<(string Name, BranchStart Start, bool Track, bool Switch)> CreateAtCalls { get; } = new();

    public Exception? CreateAtFailure { get; set; }

    /// <summary>Adds the new local branch to the list (as Git would), at the start's ref or commit; the status is left to the test.</summary>
    public Task CreateAtAsync(string repositoryPath, string branchName, BranchStart start, bool track, bool switchToIt, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        CreateAtCalls.Add((branchName, start, track, switchToIt));
        if (CreateAtFailure is not null)
        {
            throw CreateAtFailure;
        }

        var tip = Refs.TryGetValue(start.Revision, out var id) ? id : start.Revision;
        Branches.Add(new GitBranch(branchName, "refs/heads/" + branchName, tip) { Upstream = track ? start.Label : null });
        return Task.CompletedTask;
    }

    public List<(string Name, string? RemoteBranch)> SetUpstreamCalls { get; } = new();

    public Exception? SetUpstreamFailure { get; set; }

    /// <summary>Sets or clears the listed local branch's upstream (as Git would); the status is left to the test.</summary>
    public Task SetUpstreamAsync(string repositoryPath, string branchName, string? remoteBranch, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        SetUpstreamCalls.Add((branchName, remoteBranch));
        if (SetUpstreamFailure is not null)
        {
            throw SetUpstreamFailure;
        }

        var index = Branches.FindIndex(b => !b.IsRemote && b.Name == branchName);
        if (index >= 0)
        {
            Branches[index] = Branches[index] with { Upstream = remoteBranch, UpstreamGone = false, Ahead = 0, Behind = 0 };
        }

        return Task.CompletedTask;
    }

    public List<(string Local, string Remote)> CheckOutRemoteCalls { get; } = new();

    public Task CheckOutRemoteAsync(string repositoryPath, string localName, string remoteBranch, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        CheckOutRemoteCalls.Add((localName, remoteBranch));
        return SwitchFailure is not null ? throw SwitchFailure : Task.CompletedTask;
    }

    public List<string> SwitchCalls { get; } = new();

    public Exception? SwitchFailure { get; set; }

    public Task SwitchAsync(string repositoryPath, string branchName, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        SwitchCalls.Add(branchName);
        return SwitchFailure is not null ? throw SwitchFailure : Task.CompletedTask;
    }

    public List<(string Root, string[] Paths)> DiscardCalls { get; } = new();

    public Exception? DiscardFailure { get; set; }

    public Task<string> DiscardAsync(string repositoryPath, IReadOnlyList<string> relativePaths, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DiscardCalls.Add((repositoryPath, relativePaths.ToArray()));
        return DiscardFailure is not null ? throw DiscardFailure : Task.FromResult("abc1234def");
    }

    /// <summary>Each Discard all: whether untracked files went too.</summary>
    public List<bool> DiscardAllCalls { get; } = new();

    public Task<string?> DiscardAllAsync(string repositoryPath, bool includeUntracked, string message, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DiscardAllCalls.Add(includeUntracked);
        return DiscardFailure is not null ? throw DiscardFailure : Task.FromResult<string?>("abc1234def");
    }

    public int BackupCalls => BackupMessages.Count;

    public List<string> BackupMessages { get; } = new();

    public Task<string> BackUpAsync(string repositoryPath, string message, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        BackupMessages.Add(message);
        return DiscardFailure is not null ? throw DiscardFailure : Task.FromResult("abc1234def");
    }

    public List<string> Remotes { get; } = new() { "origin" };

    public int FetchCalls { get; private set; }

    public Func<CancellationToken, Task>? FetchHook { get; set; }

    public Exception? FetchFailure { get; set; }

    public List<GitPushTarget> PushCalls { get; } = new();

    public Exception? PushFailure { get; set; }

    public async Task PushAsync(string repositoryPath, GitPushTarget target, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        PushCalls.Add(target);
        await RemoteAsync(progress, cancellationToken);
        if (PushFailure is not null)
        {
            throw PushFailure;
        }
    }

    /// <summary>
    /// Runs inside every fetch, pull, push and force push with the progress the workflow passed: report recorded Git
    /// progress, or wait on the token to be cancelled.
    /// </summary>
    public Func<IProgress<GitProgress>?, CancellationToken, Task>? RemoteHook { get; set; }

    /// <summary>The progress the last fetch, pull or push was given.</summary>
    public IProgress<GitProgress>? RemoteProgress { get; private set; }

    private Task RemoteAsync(IProgress<GitProgress>? progress, CancellationToken cancellationToken)
    {
        RemoteProgress = progress;
        return RemoteHook?.Invoke(progress, cancellationToken) ?? Task.CompletedTask;
    }

    public List<GitForcePush> ForcePushCalls { get; } = new();

    public Exception? ForcePushFailure { get; set; }

    /// <summary>Commits by ref name, for <see cref="ReadRefAsync"/>; a ref not listed does not exist.</summary>
    public Dictionary<string, string> Refs { get; } = new();

    /// <summary>What <see cref="ReadOverwrittenAsync"/> lists (newest first).</summary>
    public List<GitCommitSummary> Overwritten { get; } = new();

    public async Task ForcePushAsync(string repositoryPath, GitForcePush push, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ForcePushCalls.Add(push);
        await RemoteAsync(progress, cancellationToken);
        if (ForcePushFailure is not null)
        {
            throw ForcePushFailure;
        }
    }

    public List<(string Remote, string Name, string ExpectedTip)> RemoteDeleteCalls { get; } = new();

    public Exception? RemoteDeleteFailure { get; set; }

    /// <summary>Deletes the listed remote-tracking branch, as Git does after the push; the status is left to the test.</summary>
    public async Task DeleteRemoteBranchAsync(string repositoryPath, string remote, string name, string expectedTip, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RemoteDeleteCalls.Add((remote, name, expectedTip));
        await RemoteAsync(progress, cancellationToken);
        if (RemoteDeleteFailure is not null)
        {
            throw RemoteDeleteFailure;
        }

        Branches.RemoveAll(b => b.IsRemote && b.FullRef == $"refs/remotes/{remote}/{name}");
    }

    /// <summary>Default branch by remote (what refs/remotes/&lt;remote&gt;/HEAD points to); a remote not listed has none.</summary>
    public Dictionary<string, string> DefaultBranches { get; } = new();

    public Task<string?> ReadDefaultBranchAsync(string repositoryPath, string remote, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(DefaultBranches.TryGetValue(remote, out var name) ? name : null);

    public Task<string?> ReadRefAsync(string repositoryPath, string refName, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(Refs.TryGetValue(refName, out var id) ? id : null);

    public Task<(IReadOnlyList<GitCommitSummary> Commits, int Total)> ReadOverwrittenAsync(string repositoryPath, string remoteRef, int limit, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult<(IReadOnlyList<GitCommitSummary>, int)>((Overwritten.Take(limit).ToList(), Overwritten.Count));

    public int PullCalls { get; private set; }

    public bool PullMoves { get; set; } = true;

    public Exception? PullFailure { get; set; }

    public async Task<bool> PullFastForwardAsync(string repositoryPath, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        PullCalls++;
        await RemoteAsync(progress, cancellationToken);
        return PullFailure is not null ? throw PullFailure : PullMoves;
    }

    public Task<IReadOnlyList<string>> ListRemotesAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(Remotes.ToArray());

    /// <summary>How many remote-tracking branches the next fetch reports as updated.</summary>
    public int FetchUpdates { get; set; }

    public async Task<int> FetchAsync(string repositoryPath, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        FetchCalls++;
        await RemoteAsync(progress, cancellationToken);
        if (FetchHook is not null)
        {
            await FetchHook(cancellationToken);
        }

        return FetchFailure is not null ? throw FetchFailure : FetchUpdates;
    }

    public GitExecutableInfo Executable { get; set; } = new("fake-git", "2.45.1.windows.1", GitExecutableSourceKind.SystemDiscovered);

    public int ResolveCalls { get; private set; }

    // candidate path -> canonical root; unknown candidates are "not a repository".
    public Dictionary<string, string> Roots { get; } = new();

    public Dictionary<string, GitRepositoryStatus> Statuses { get; } = new();

    public List<(string Root, GitExecutableInfo Executable)> StatusCalls { get; } = new();

    public List<GitExecutableInfo> LocatorExecutables { get; } = new();

    public Func<string, CancellationToken, Task>? StatusHook { get; set; }

    public Exception? StatusFailure { get; set; }

    public List<(string Operation, string Root, string[] Paths)> IndexCalls { get; } = new();

    public Func<CancellationToken, Task>? IndexHook { get; set; }

    public Exception? IndexFailure { get; set; }

    public string? Identity { get; set; } = "Test <test@example.com>";

    public List<(string Root, string Summary, string Body)> CommitCalls { get; } = new();

    public Func<CancellationToken, Task>? CommitHook { get; set; }

    public Exception? CommitFailure { get; set; }

    public List<(string Root, GitDiffTarget Target)> DiffCalls { get; } = new();

    public Func<GitDiffTarget, CancellationToken, Task<GitDiffContent>>? DiffHook { get; set; }

    public GitDiffContent DiffContent { get; set; } = new(GitDiffKind.Text, "@@ -1 +1 @@\n-old\n+new\n");

    public AppState State { get; set; } = AppState.Empty;

    public Exception? LoadFailure { get; set; }

    public Exception? SaveFailure { get; set; }

    public List<AppState> SavedStates { get; } = new();

    public Dictionary<string, CommitDraft> Drafts { get; } = new();

    public HashSet<string> MissingDirectories { get; } = new();

    public void AddRepository(string root, GitRepositoryStatus status, params string[] aliases)
    {
        Roots[root] = root;
        foreach (var alias in aliases)
        {
            Roots[alias] = root;
        }

        Statuses[root] = status;
    }

    public Task<GitExecutableInfo> ResolveAsync(GitInstallationRequest request, CancellationToken cancellationToken = default)
    {
        ResolveCalls++;
        return ResolveFailure is not null ? Task.FromException<GitExecutableInfo>(ResolveFailure) : Task.FromResult(Executable);
    }

    /// <summary>Simulates Git not being installed; set back to null to "install" it.</summary>
    public Exception? ResolveFailure { get; set; }

    public bool CandidateDirectoryExists(string candidatePath) => !MissingDirectories.Contains(candidatePath);

    public Task<string> ResolveRepositoryRootAsync(string candidatePath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        LocatorExecutables.Add(executable);
        return Roots.TryGetValue(candidatePath, out var root)
            ? Task.FromResult(root)
            : throw new InvalidOperationException($"'{candidatePath}' is not inside a Git repository.");
    }

    public async Task<GitRepositoryStatus> GetStatusAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        StatusCalls.Add((repositoryPath, executable));
        if (StatusHook is not null)
        {
            await StatusHook(repositoryPath, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return StatusFailure is not null ? throw StatusFailure : Statuses[repositoryPath];
    }

    public Task StageAsync(string repositoryPath, IReadOnlyList<string> relativePaths, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        RecordIndexAsync("stage", repositoryPath, relativePaths, cancellationToken);

    public Task UnstageAsync(string repositoryPath, IReadOnlyList<string> relativePaths, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        RecordIndexAsync("unstage", repositoryPath, relativePaths, cancellationToken);

    public Task RemoveAsync(string repositoryPath, IReadOnlyList<string> relativePaths, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        RecordIndexAsync("remove", repositoryPath, relativePaths, cancellationToken);

    /// <summary>Leftover conflict-marker lines by path, for Mark resolved's check.</summary>
    public Dictionary<string, int[]> Markers { get; } = new();

    public Task<IReadOnlyList<int>> FindConflictMarkersAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<int>>(Markers.TryGetValue(relativePath, out var lines) ? lines : []);

    private async Task RecordIndexAsync(string operation, string root, IReadOnlyList<string> paths, CancellationToken token)
    {
        IndexCalls.Add((operation, root, paths.ToArray()));
        if (IndexHook is not null)
        {
            await IndexHook(token);
        }

        if (IndexFailure is not null)
        {
            throw IndexFailure;
        }
    }

    public List<GitHunkRequest> HunkCalls { get; } = new();

    /// <summary>What applying a hunk returns; <see cref="OnHunk"/> runs first (e.g. to change the status as Git would).</summary>
    public HunkApplyResult HunkResult { get; set; } = HunkApplyResult.Applied;

    public Action<GitHunkRequest>? OnHunk { get; set; }

    public Task<HunkApplyResult> ApplyAsync(string repositoryPath, GitHunkRequest request, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        HunkCalls.Add(request);
        OnHunk?.Invoke(request);
        return Task.FromResult(HunkResult);
    }

    public Task<string?> ReadAuthorIdentityAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(Identity);

    public async Task<GitCommitResult> CommitAsync(string repositoryPath, string summary, string body, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        CommitCalls.Add((repositoryPath, summary, body));
        if (CommitHook is not null)
        {
            await CommitHook(cancellationToken);
        }

        return CommitFailure is not null ? throw CommitFailure : new GitCommitResult("abc1234", summary);
    }

    public List<(string Root, string Summary, string Body)> AmendCalls { get; } = new();

    /// <summary>What HEAD is for amend; null is an unborn branch.</summary>
    public GitLastCommit? LastCommit { get; set; } = new("a1b2c3d4e5f60718293a4b5c6d7e8f9a0b1c2d3e", "Fix rounding", "Body text", DateTimeOffset.Now.AddHours(-2));

    public List<string> RemoteBranchesWithHead { get; } = new();

    public Task<GitCommitResult> AmendAsync(string repositoryPath, string summary, string body, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        AmendCalls.Add((repositoryPath, summary, body));
        return CommitFailure is not null ? throw CommitFailure : Task.FromResult(new GitCommitResult("e4f5a6b", summary));
    }

    public Task<GitLastCommit?> ReadLastCommitAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(LastCommit);

    public Task<IReadOnlyList<string>> ReadRemoteBranchesWithHeadAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(RemoteBranchesWithHead.ToArray());

    public async Task<GitDiffContent> GetDiffAsync(string repositoryPath, GitDiffTarget target, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DiffCalls.Add((repositoryPath, target));
        return DiffHook is null ? DiffContent : await DiffHook(target, cancellationToken);
    }

    public Task<AppState> LoadAsync(CancellationToken cancellationToken = default) =>
        LoadFailure is not null ? throw LoadFailure : Task.FromResult(State);

    public Task SaveAsync(AppState state, CancellationToken cancellationToken = default)
    {
        if (SaveFailure is not null)
        {
            throw SaveFailure;
        }

        SavedStates.Add(state);
        return Task.CompletedTask;
    }

    Task<CommitDraft> ICommitDraftStore.LoadAsync(string repositoryRoot, CancellationToken cancellationToken) =>
        Task.FromResult(Drafts.GetValueOrDefault(repositoryRoot) ?? CommitDraft.Empty);

    Task ICommitDraftStore.SaveAsync(string repositoryRoot, CommitDraft draft, CancellationToken cancellationToken)
    {
        if (draft.IsEmpty)
        {
            Drafts.Remove(repositoryRoot);
        }
        else
        {
            Drafts[repositoryRoot] = draft;
        }

        return Task.CompletedTask;
    }
}
