using GitGui.Application.Changes;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Resolving conflicts and committing a merge through the real stack.</summary>
public sealed class ResolveAndCommitMergeTests
{
    private static async Task CommitAsync(TempRepo repo, string path, string? content, string message)
    {
        if (content is null)
        {
            await repo.GitAsync("rm", "-q", "--", path);
        }
        else
        {
            repo.Write(path, content);
            await repo.GitAsync("add", "--", path);
        }

        await repo.GitAsync("commit", "-q", "-m", message);
    }

    /// <summary>README.md changed (or deleted) on both sides, then <c>git merge feature</c> stops on it.</summary>
    private static async Task<(TempRepo Repo, RealStack Stack)> ConflictAsync(string? ours = "main side\n", string? theirs = "feature side\n")
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "README.md", theirs, "feature readme");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "README.md", ours, "main readme");
        await repo.TryGitAsync("merge", "--no-edit", "feature");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        return (repo, stack);
    }

    private static Task<OperationOutcome> ResolveAsync(RealStack stack, ConflictResolution resolution, string path = "README.md") =>
        stack.Conflicts.ResolveAsync(new ConflictRequest(stack.Sessions.Current!.Session.Id, stack.Sessions.Current.Revision, path, resolution));

    private static async Task<int> ParentsAsync(TempRepo repo) =>
        (await repo.GitAsync("rev-list", "--parents", "-n", "1", "HEAD")).Trim().Split(' ').Length - 1;

    [Fact]
    public async Task Markers_are_found_then_resolving_and_committing_records_both_parents()
    {
        var (repo, stack) = await ConflictAsync();
        using var _ = repo;
        Assert.Equal(3, (await stack.Conflicts.FindMarkersAsync("README.md")).Count);
        Assert.Equal(OperationStatus.Rejected, (await stack.CommitAsync("too early")).Status);

        repo.Write("README.md", "both sides\n");
        Assert.Empty(await stack.Conflicts.FindMarkersAsync("README.md"));
        var resolved = await ResolveAsync(stack, ConflictResolution.MarkResolved);
        Assert.Equal("Marked 'README.md' resolved · no conflicts left", resolved.Message);
        Assert.Equal(GitOperationKind.Merge, stack.Sessions.Current!.Status.InProgressOperation);

        var committed = await stack.CommitAsync("Merge branch 'feature'");

        Assert.True(committed.IsSuccess, committed.Message);
        Assert.StartsWith("Merged feature into main · ", committed.Message);
        Assert.Equal(2, await ParentsAsync(repo));
        Assert.Equal(GitOperationKind.None, stack.Sessions.Current!.Status.InProgressOperation);
        Assert.Equal("both sides\n", repo.Read("README.md"));
    }

    [Fact]
    public async Task A_merge_resolved_to_our_version_commits_with_nothing_staged()
    {
        var (repo, stack) = await ConflictAsync();
        using var _ = repo;
        repo.Write("README.md", "main side\n");
        await ResolveAsync(stack, ConflictResolution.MarkResolved);
        Assert.DoesNotContain(stack.Sessions.Current!.Status.Files, file => file.HasStagedChange);

        var committed = await stack.CommitAsync("Merge branch 'feature', keeping ours");

        Assert.True(committed.IsSuccess, committed.Message);
        Assert.Equal(2, await ParentsAsync(repo));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_deleted_by_them_can_be_kept_or_deleted(bool keep)
    {
        var (repo, stack) = await ConflictAsync(theirs: null);
        using var _ = repo;
        var file = Assert.Single(stack.Sessions.Current!.Status.Files, entry => entry.IsUnmerged);
        Assert.Equal(ConflictDeletion.ByThem, ConflictWorkflow.Deletion(file));

        var outcome = await ResolveAsync(stack, keep ? ConflictResolution.Keep : ConflictResolution.Delete);
        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.True((await stack.CommitAsync("Merge branch 'feature'")).IsSuccess);

        Assert.Equal(keep, repo.Exists("README.md"));
        Assert.Equal(keep, (await repo.TryGitAsync("cat-file", "-e", "HEAD:README.md")).ExitCode == 0);
    }

    [Fact]
    public async Task A_file_deleted_by_us_is_listed_as_ours_and_can_be_kept()
    {
        var (repo, stack) = await ConflictAsync(ours: null);
        using var _ = repo;
        var file = Assert.Single(stack.Sessions.Current!.Status.Files, entry => entry.IsUnmerged);
        Assert.Equal(ConflictDeletion.ByUs, ConflictWorkflow.Deletion(file));

        Assert.True((await ResolveAsync(stack, ConflictResolution.Keep)).IsSuccess);
        Assert.True((await stack.CommitAsync("Merge branch 'feature'")).IsSuccess);

        Assert.Equal("feature side\n", repo.Read("README.md"));
    }

    [Fact]
    public async Task A_squash_is_finished_by_a_normal_commit_with_one_parent_and_its_message_is_prepared()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        using var _ = repo;
        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "f.txt", "f\n", "feature work");
        await repo.GitAsync("switch", "-q", "main");
        await repo.GitAsync("merge", "-q", "--squash", "feature");
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(repo.Root);

        Assert.StartsWith("Squashed commit of the following:", await stack.Commits.LoadMergeMessageAsync(snapshot));
        var committed = await stack.CommitAsync("Squash feature");

        Assert.True(committed.IsSuccess, committed.Message);
        Assert.Equal(1, await ParentsAsync(repo));
        Assert.Equal("f\n", repo.Read("f.txt"));
    }
}
