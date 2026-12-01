using GitGui.Application.Changes;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>
/// A pull's automatic stash restored onto new commits and conflicting, through the real stack: the status names the
/// stash, Discard all backs everything up (which <c>git stash create</c> cannot do mid-conflict) and resets, and one
/// side can be taken for every file.
/// </summary>
public sealed class UncommittedConflictScenarioTests
{
    private const string Autostash = "SmartGit: automatic stash on Pull.";

    // README.md: committed "# readme", stashed "mine", then committed "pulled" (two commits) and the stash restored on top.
    // other.txt is a stashed change that does not conflict; notes.txt is untracked.
    private static async Task<(TempRepo Repo, RealStack Stack)> ConflictAsync()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("other.txt", "other\n");
        await repo.GitAsync("add", "other.txt");
        await repo.GitAsync("commit", "-q", "-m", "other");
        repo.Write("README.md", "mine\n");
        repo.Write("other.txt", "other, edited\n");
        await repo.GitAsync("stash", "push", "-q", "-m", Autostash);
        repo.Write("README.md", "pulled\n");
        await repo.GitAsync("commit", "-q", "-am", "pulled 1");
        repo.Write("extra.txt", "extra\n");
        await repo.GitAsync("add", "extra.txt");
        await repo.GitAsync("commit", "-q", "-m", "pulled 2");
        var popped = await repo.TryGitAsync("stash", "pop");
        Assert.NotEqual(0, popped.ExitCode);
        repo.Write("notes.txt", "untracked\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        return (repo, stack);
    }

    [Fact]
    public async Task The_status_names_the_stash_the_conflict_came_from()
    {
        var (repo, stack) = await ConflictAsync();
        using var _ = repo;

        var status = stack.Sessions.Current!.Status;

        Assert.Equal(GitOperationKind.None, status.InProgressOperation);
        var uncommitted = Assert.IsType<GitUncommittedConflict>(status.Uncommitted);
        Assert.Equal(Autostash, uncommitted.StashMessage);
        Assert.True(uncommitted.IsAutostash);
        Assert.Equal(2, uncommitted.NewCommits);
    }

    [Fact]
    public async Task Discard_all_resets_a_conflict_and_its_backup_brings_every_edit_back()
    {
        var (repo, stack) = await ConflictAsync();
        using var _ = repo;
        var current = stack.Sessions.Current!;

        var outcome = await stack.Discards.DiscardAllAsync(new DiscardAllRequest(current.Session.Id, current.Revision, IncludeUntracked: false));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Contains("git stash apply", outcome.Message);
        Assert.Contains($"the stash '{Autostash}' is still saved", outcome.Message);
        Assert.Equal("pulled\n", repo.Read("README.md"));
        Assert.Equal("other\n", repo.Read("other.txt"));
        Assert.True(repo.Exists("notes.txt"), "untracked files stay unless asked");
        Assert.All(stack.Sessions.Current!.Status.Files, file => Assert.True(file.IsUntracked));

        var list = await repo.GitAsync("stash", "list");
        Assert.Contains(GitStash.BackupAllMessage, list);
        Assert.Contains(Autostash, list);
        await repo.GitAsync("stash", "apply", "stash@{0}");
        Assert.Contains("mine", repo.Read("README.md"));
        Assert.Contains("<<<<<<<", repo.Read("README.md"));
        Assert.Equal("other, edited\n", repo.Read("other.txt"));
    }

    [Fact]
    public async Task Discard_all_with_untracked_files_deletes_them_and_backs_them_up()
    {
        var (repo, stack) = await ConflictAsync();
        using var _ = repo;
        var current = stack.Sessions.Current!;

        var outcome = await stack.Discards.DiscardAllAsync(new DiscardAllRequest(current.Session.Id, current.Revision, IncludeUntracked: true));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.False(repo.Exists("notes.txt"));
        Assert.Empty(stack.Sessions.Current!.Status.Files);
        await repo.GitAsync("stash", "apply", "stash@{0}");
        Assert.Equal("untracked\n", repo.Read("notes.txt"));
    }

    [Fact]
    public async Task Discard_all_on_a_clean_tracked_tree_makes_no_backup()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("notes.txt", "untracked\n");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var current = stack.Sessions.Current!;

        var outcome = await stack.Discards.DiscardAllAsync(new DiscardAllRequest(current.Session.Id, current.Revision, IncludeUntracked: false));

        Assert.False(outcome.IsSuccess);
        Assert.Equal("There are no changes to discard.", outcome.Message);
        Assert.True(repo.Exists("notes.txt"));
    }

    [Fact]
    public async Task Taking_your_edits_for_all_files_resolves_every_conflict()
    {
        var (repo, stack) = await ConflictAsync();
        using var _ = repo;
        var current = stack.Sessions.Current!;
        var paths = ConflictEditorWorkflow.SideTakeable(current.Status);

        var outcome = await stack.ConflictEditor.TakeSideForAllAsync(new ConflictSideAllRequest(current.Session.Id, current.Revision, paths, ConflictSide.Theirs, "your edits"));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Used your edits in 1 file · no conflicts left", outcome.Message);
        Assert.Equal("mine\n", repo.Read("README.md"));
        Assert.DoesNotContain(stack.Sessions.Current!.Status.Files, file => file.IsUnmerged);
        Assert.Null(stack.Sessions.Current!.Status.Uncommitted);
    }
}
