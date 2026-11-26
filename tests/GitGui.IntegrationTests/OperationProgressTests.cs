using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>What the status reads about a paused operation, and aborting it, against real Git.</summary>
public sealed class OperationProgressTests : IDisposable
{
    private static readonly GitProcessRunner Runner = new();
    private readonly GitRepositoryStatusService _status = new(Runner, new GitStatusParser());
    private readonly GitMergeService _merges = new(Runner);
    private TempRepo? _repo;

    public void Dispose() => _repo?.Dispose();

    private static async Task CommitAsync(TempRepo repo, string path, string content, string message)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", "--", path);
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    /// <summary>"feature" and "main" both change README.md (conflict), and feature adds two more commits.</summary>
    private async Task<TempRepo> DivergedAsync()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await _repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(_repo, "README.md", "feature side\n", "feature readme");
        await CommitAsync(_repo, "a.txt", "a\n", "feature a");
        await CommitAsync(_repo, "b.txt", "b\n", "feature b");
        await _repo.GitAsync("switch", "-q", "main");
        await CommitAsync(_repo, "README.md", "main side\n", "main readme");
        return _repo;
    }

    private async Task<GitRepositoryStatus> StatusAsync() => await _status.GetStatusAsync(_repo!.Root, _repo.Executable);

    private async Task<string> HeadAsync() => (await _repo!.GitAsync("rev-parse", "HEAD")).Trim();

    [Fact]
    public async Task A_conflicted_merge_reads_its_source_and_abort_goes_back()
    {
        var repo = await DivergedAsync();
        var head = await HeadAsync();
        await repo.TryGitAsync("merge", "--no-edit", "feature");

        var status = await StatusAsync();
        Assert.Equal(GitOperationKind.Merge, status.InProgressOperation);
        Assert.Equal(new GitOperationProgress(GitOperationKind.Merge) { Source = "feature" }, status.Operation);

        await _merges.AbortAsync(repo.Root, GitOperationKind.Merge, repo.Executable);
        Assert.Equal(head, await HeadAsync());
        Assert.Null((await StatusAsync()).Operation);
    }

    [Fact]
    public async Task Aborting_a_merge_started_with_autostash_puts_the_changes_back()
    {
        var repo = await DivergedAsync();
        repo.Write("local.txt", "x\n");
        await repo.GitAsync("add", "local.txt");
        await repo.GitAsync("commit", "-q", "-m", "local file");
        repo.Write("local.txt", "my edit\n");
        await repo.TryGitAsync("merge", "--autostash", "--no-edit", "feature");
        Assert.True((await StatusAsync()).Operation!.HasAutostash);

        await _merges.AbortAsync(repo.Root, GitOperationKind.Merge, repo.Executable);

        Assert.Equal("my edit\n", repo.Read("local.txt"));
        Assert.Equal(GitOperationKind.None, (await StatusAsync()).InProgressOperation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stopped_rebase_reads_branch_onto_and_step_on_both_backends(bool apply)
    {
        var repo = await DivergedAsync();
        await repo.GitAsync("switch", "-q", "feature");
        var before = await HeadAsync();
        await repo.TryGitAsync(apply ? ["rebase", "--apply", "main"] : ["rebase", "main"]);

        var operation = (await StatusAsync()).Operation!;

        Assert.Equal(GitOperationKind.Rebase, operation.Kind);
        Assert.Equal("feature", operation.Branch);
        Assert.Equal("main", operation.Onto);
        Assert.Equal((1, 3), (operation.Step, operation.Total));
        Assert.Equal(before, operation.OriginalHead);

        await _merges.AbortAsync(repo.Root, GitOperationKind.Rebase, repo.Executable);
        Assert.Equal(before, await HeadAsync());
        Assert.Equal("feature", (await repo.GitAsync("branch", "--show-current")).Trim());
    }

    [Theory]
    [InlineData(GitOperationKind.CherryPick, "cherry-pick")]
    [InlineData(GitOperationKind.Revert, "revert")]
    public async Task A_stopped_cherry_pick_or_revert_reads_its_commit_and_aborts(GitOperationKind kind, string command)
    {
        var repo = await DivergedAsync();
        var pick = (await repo.GitAsync("rev-parse", "feature~2")).Trim();
        if (kind == GitOperationKind.Revert)
        {
            await CommitAsync(repo, "README.md", "main again\n", "main readme again");
            pick = (await repo.GitAsync("rev-parse", "HEAD~1")).Trim();
        }

        var head = await HeadAsync();
        await repo.TryGitAsync(command, "--no-edit", pick);

        var operation = (await StatusAsync()).Operation!;
        Assert.Equal(kind, operation.Kind);
        Assert.Equal(pick[..7], operation.Source);

        await _merges.AbortAsync(repo.Root, kind, repo.Executable);
        Assert.Equal(head, await HeadAsync());
        Assert.Equal(GitOperationKind.None, (await StatusAsync()).InProgressOperation);
    }

    [Fact]
    public async Task Aborting_when_nothing_is_in_progress_fails_with_git_s_reason()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);

        var failure = await Assert.ThrowsAsync<GitCommandException>(() => _merges.AbortAsync(_repo.Root, GitOperationKind.Merge, _repo.Executable));

        Assert.Contains("could not abort the merge", failure.Message);
        Assert.NotEmpty(failure.Details);
    }
}
