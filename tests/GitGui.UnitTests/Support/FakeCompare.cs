using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>Scripted compare sides, bases, file lists and conflicts. Its own class, like <see cref="FakeRebase"/>.</summary>
internal sealed class FakeCompare : IGitCompareService
{
    /// <summary>Sides by worktree path or full ref. Unknown ones read as tree "tree:&lt;key&gt;" on commit "head:&lt;key&gt;".</summary>
    public Dictionary<string, CompareSide> Sides { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a worktree side reads as with uncommitted changes included; falls back to <see cref="Sides"/>.</summary>
    public Dictionary<string, CompareSide> Uncommitted { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>File lists by (from tree, to tree); missing pairs are empty.</summary>
    public Dictionary<(string From, string To), CompareFileList> Lists { get; } = new();

    public CompareBase? Base { get; set; } = new("base", 1, 1);

    public CompareConflicts Conflicts { get; set; } = new(CompareConflictCheck.Done, []);

    public List<(string Path, bool IncludeUncommitted)> SnapshotCalls { get; } = new();

    public List<(string From, string To, string Path)> DiffCalls { get; } = new();

    public Exception? Failure { get; set; }

    /// <summary>What every file diff shows; null shows a one-line diff naming the two trees.</summary>
    public string? DiffText { get; set; }

    /// <summary>Awaited at the start of each snapshot, to hold a read open.</summary>
    public Func<CancellationToken, Task>? SnapshotHook { get; set; }

    public static CompareFileList Files(params GitCommitFile[] files) => new(files, files.Length);

    public static GitCommitFile File(string path, GitFileState state = GitFileState.Modified) => new(path, null, state) { Added = 1, Deleted = 1 };

    public async Task<CompareSide> SnapshotAsync(string worktreePath, bool includeUncommitted, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        SnapshotCalls.Add((worktreePath, includeUncommitted));
        if (SnapshotHook is { } hook)
        {
            await hook(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfFailing();
        return includeUncommitted && Uncommitted.TryGetValue(worktreePath, out var dirty) ? dirty : Side(worktreePath);
    }

    public Task<CompareSide> ResolveAsync(string repositoryPath, string fullRef, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        return Task.FromResult(Side(fullRef));
    }

    public Task<CompareBase?> MergeBaseAsync(string repositoryPath, string? headA, string? headB, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(headA is null || headB is null ? null : Base);

    public Task<CompareFileList> ListAsync(string repositoryPath, string fromTree, string toTree, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(Lists.TryGetValue((fromTree, toTree), out var list) ? list : CompareFileList.Empty);

    public Task<GitDiffContent> FileDiffAsync(string repositoryPath, string fromTree, string toTree, GitCommitFile file, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DiffCalls.Add((fromTree, toTree, file.Path));
        var text = DiffText ?? $"diff --git a/{file.Path} b/{file.Path}\n--- a/{file.Path}\n+++ b/{file.Path}\n@@ -1 +1 @@\n-{fromTree}\n+{toTree}\n";
        return Task.FromResult(new GitDiffContent(GitDiffKind.Text, text));
    }

    public Task<CompareConflicts> ConflictsAsync(string repositoryPath, CompareSide a, CompareSide b, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(Base is null ? CompareConflicts.NotRun(CompareConflictCheck.NoBase) : Conflicts);

    private CompareSide Side(string key) => Sides.TryGetValue(key, out var side) ? side : new CompareSide($"tree:{key}", $"head:{key}");

    private void ThrowIfFailing()
    {
        if (Failure is { } failure)
        {
            throw failure;
        }
    }
}
