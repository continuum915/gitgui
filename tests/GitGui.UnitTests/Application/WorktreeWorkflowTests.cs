using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Application.Worktrees;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>Reads with the snapshot, and add/remove/prune as mutation plans.</summary>
public sealed class WorktreeWorkflowTests
{
    private const string Main = Harness.RepoA;
    private const string Limits = @"C:\repos\a.limits";
    private const string Gone = @"C:\repos\a.gone";

    private readonly Harness _h = new();

    private FakeWorktrees Fake => _h.Worktrees;

    private async Task<GitGui.Application.Sessions.RepositorySnapshot> OpenAsync()
    {
        Fake.Arrange(Main, "main", FakeWorktrees.Make(Limits, "feature/limits"), FakeWorktrees.Make(Gone, null, missing: true));
        _h.Git.AddRepository(Limits, Harness.Status());
        return await _h.OpenAAsync();
    }

    [Fact]
    public async Task The_list_is_read_for_the_current_scope_and_an_old_scope_is_obsolete()
    {
        var snapshot = await OpenAsync();
        var scope = _h.WorktreeReads.CurrentScope!;

        var result = await _h.WorktreeReads.LoadAsync(scope);
        Assert.Equal(BranchesStatus.Loaded, result.Status);
        Assert.Equal([Main, Limits, Gone], result.Worktrees!.Select(w => w.Path));

        _h.Git.Statuses[Main] = Harness.Status(Harness.Modified("a.txt"));
        await _h.Sessions.RefreshAsync();
        Assert.NotEqual(snapshot.Revision, _h.Sessions.Current!.Revision);
        Assert.Equal(BranchesStatus.Obsolete, (await _h.WorktreeReads.LoadAsync(scope)).Status);
    }

    [Fact]
    public async Task Change_counts_come_from_the_worktree()
    {
        await OpenAsync();
        Fake.Counts[Limits] = new GitChangeCount(2, 1);

        Assert.Equal(3, (await _h.WorktreeReads.ChangeCountAsync(Limits))!.Total);
    }

    [Fact]
    public async Task Add_runs_under_the_lock_and_can_open_the_new_worktree()
    {
        var snapshot = await OpenAsync();
        var add = new GitWorktreeAdd(@"C:\repos\a.spike", "spike", WorktreeBranchMode.New, "main");

        var outcome = await _h.WorktreeChanges.AddAsync(new AddWorktreeRequest(snapshot.Session.Id, snapshot.Revision, add, OpenIt: true));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Added worktree a.spike · on spike", outcome.Message);
        Assert.Equal([add], Fake.AddCalls);
        Assert.Equal(@"C:\repos\a.spike", _h.Sessions.Current!.Session.Root);
    }

    [Fact]
    public async Task Add_without_opening_stays_on_the_open_worktree()
    {
        var snapshot = await OpenAsync();

        var outcome = await _h.WorktreeChanges.AddAsync(new AddWorktreeRequest(snapshot.Session.Id, snapshot.Revision,
            new GitWorktreeAdd(@"C:\repos\a.spike", "spike", WorktreeBranchMode.New, "main"), OpenIt: false));

        Assert.True(outcome.IsSuccess);
        Assert.Equal(Main, _h.Sessions.Current!.Session.Root);
    }

    [Fact]
    public async Task Add_refuses_a_branch_another_worktree_has()
    {
        var snapshot = await OpenAsync();

        var outcome = await _h.WorktreeChanges.AddAsync(new AddWorktreeRequest(snapshot.Session.Id, snapshot.Revision,
            new GitWorktreeAdd(@"C:\repos\a.two", "feature/limits", WorktreeBranchMode.Existing), OpenIt: true));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal($"feature/limits is checked out in the worktree at {Limits}. Open that worktree instead.", outcome.Message);
        Assert.Empty(Fake.AddCalls);
    }

    [Fact]
    public async Task Remove_passes_the_confirmed_force_and_keeps_the_branch()
    {
        var snapshot = await OpenAsync();

        var outcome = await _h.WorktreeChanges.RemoveAsync(new RemoveWorktreeRequest(snapshot.Session.Id, snapshot.Revision, Limits, WorktreeRemoveForce.Changes));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Removed worktree a.limits · branch feature/limits is kept", outcome.Message);
        Assert.Equal([(Limits, WorktreeRemoveForce.Changes)], Fake.RemoveCalls);
    }

    [Fact]
    public async Task A_refused_remove_is_a_warning_with_gits_reason()
    {
        var snapshot = await OpenAsync();
        Fake.Failure = new GitCommandException($"{Limits} has uncommitted or untracked files, so it was not removed.",
            new GitCommandResult(128, "", "fatal: contains modified or untracked files"), isRefusal: true);

        var outcome = await _h.WorktreeChanges.RemoveAsync(new RemoveWorktreeRequest(snapshot.Session.Id, snapshot.Revision, Limits, WorktreeRemoveForce.None));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("modified or untracked", outcome.Details);
    }

    [Fact]
    public async Task The_main_worktree_cannot_be_removed()
    {
        var snapshot = await OpenAsync();

        var outcome = await _h.WorktreeChanges.RemoveAsync(new RemoveWorktreeRequest(snapshot.Session.Id, snapshot.Revision, Main, WorktreeRemoveForce.None));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Empty(Fake.RemoveCalls);
    }

    [Fact]
    public async Task Removing_the_open_worktree_opens_the_main_one_first()
    {
        await OpenAsync();
        await _h.Open.OpenAsync(Limits);
        var current = _h.Sessions.Current!;

        var outcome = await _h.WorktreeChanges.RemoveAsync(new RemoveWorktreeRequest(current.Session.Id, current.Revision, Limits, WorktreeRemoveForce.None));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(Main, _h.Sessions.Current!.Session.Root);
        Assert.Equal([(Limits, WorktreeRemoveForce.None)], Fake.RemoveCalls);
    }

    [Fact]
    public async Task Prune_forgets_missing_worktrees_and_refuses_when_there_are_none()
    {
        var snapshot = await OpenAsync();

        var outcome = await _h.WorktreeChanges.PruneAsync(new PruneWorktreesRequest(snapshot.Session.Id, snapshot.Revision));
        Assert.Equal("Cleaned up 1 missing worktree", outcome.Message);

        var current = _h.Sessions.Current!;
        var again = await _h.WorktreeChanges.PruneAsync(new PruneWorktreesRequest(current.Session.Id, current.Revision));
        Assert.Equal(OperationStatus.Rejected, again.Status);
        Assert.Equal(1, Fake.PruneCalls);
    }
}
