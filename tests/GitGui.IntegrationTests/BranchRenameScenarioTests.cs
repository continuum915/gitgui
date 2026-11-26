using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Renaming through the real stack over real Git.</summary>
public sealed class BranchRenameScenarioTests
{
    private static async Task<OperationOutcome> RenameAsync(RealStack stack, TempRepo repo, string name, string newName)
    {
        var current = stack.Sessions.Current!;
        var tip = (await repo.GitAsync("rev-parse", $"refs/heads/{name}")).Trim();
        return await stack.BranchEdits.RenameAsync(new RenameBranchRequest(current.Session.Id, current.Revision, name, tip, newName));
    }

    private static async Task<IReadOnlyList<string>> LocalBranchesAsync(TempRepo repo) =>
        (await repo.GitAsync("for-each-ref", "--format=%(refname:short)", "refs/heads")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task CommitAsync(TempRepo repo, string file, string content)
    {
        repo.Write(file, content);
        await repo.GitAsync("add", "-A");
        await repo.GitAsync("commit", "-q", "-m", $"change {file}");
    }

    // topic and main both change c.txt, so rebasing topic onto main stops on a conflict.
    private static async Task StopRebaseAsync(TempRepo repo, string branch)
    {
        await repo.GitAsync("switch", "-q", branch);
        var stopped = await repo.TryGitAsync("rebase", "main");
        Assert.NotEqual(0, stopped.ExitCode);
    }

    private static async Task ConflictingBranchAsync(TempRepo repo, string branch)
    {
        await CommitAsync(repo, "c.txt", "base\n");
        await repo.GitAsync("switch", "-q", "-c", branch);
        await CommitAsync(repo, "c.txt", "topic\n");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "c.txt", "main\n");
    }

    [Fact]
    public async Task A_branch_that_is_not_checked_out_is_renamed_with_its_reflog()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "topic");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await RenameAsync(stack, repo, "topic", "feature/topic");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Renamed topic to feature/topic", outcome.Message);
        Assert.Equal(["feature/topic", "main"], await LocalBranchesAsync(repo));
        Assert.Contains("renamed refs/heads/topic to refs/heads/feature/topic", await repo.GitAsync("reflog", "show", "feature/topic"));
        Assert.Equal("main", stack.Sessions.Current!.Status.Branch.Head);
    }

    [Fact]
    public async Task The_current_pushed_branch_keeps_its_upstream_and_push_still_updates_the_old_remote_name()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await local.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(local, "f.txt", "f\n");
        await local.GitAsync("push", "-q", "-u", "origin", "feature");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await RenameAsync(stack, local, "feature", "feat2");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("feat2", stack.Sessions.Current!.Status.Branch.Head);
        Assert.Equal("origin/feature", stack.Sessions.Current.Status.Branch.Upstream);
        Assert.Equal("origin", (await local.GitAsync("config", "branch.feat2.remote")).Trim());
        Assert.Equal("refs/heads/feature", (await local.GitAsync("config", "branch.feat2.merge")).Trim());
        Assert.NotEqual(0, (await local.TryGitAsync("config", "branch.feature.remote")).ExitCode);

        await CommitAsync(local, "g.txt", "g\n");
        await stack.Sessions.RefreshAsync();
        var current = stack.Sessions.Current!;
        var push = await stack.Push.PushAsync(new RemoteActionRequest(current.Session.Id, current.Revision));

        Assert.True(push.IsSuccess, push.Message);
        Assert.Equal((await local.GitAsync("rev-parse", "HEAD")).Trim(), (await origin.GitAsync("rev-parse", "refs/heads/feature")).Trim());
        Assert.NotEqual(0, (await origin.TryGitAsync("rev-parse", "--verify", "--quiet", "refs/heads/feat2")).ExitCode);
    }

    [Fact]
    public async Task A_case_only_rename_of_a_loose_ref_works()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("branch", "Case"); // a loose ref: on a case-insensitive disk "-m Case case" sees it as taken
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await RenameAsync(stack, repo, "Case", "case");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(["case", "main"], await LocalBranchesAsync(repo));
    }

    [Fact]
    public async Task A_taken_name_is_refused_and_the_other_branch_is_never_overwritten()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("switch", "-q", "-c", "topic");
        await CommitAsync(repo, "t.txt", "t\n");
        await repo.GitAsync("switch", "-q", "main");
        var mainTip = (await repo.GitAsync("rev-parse", "main")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await RenameAsync(stack, repo, "topic", "main");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("already exists", outcome.Message);
        Assert.Equal(mainTip, (await repo.GitAsync("rev-parse", "main")).Trim());
        Assert.Equal(["main", "topic"], await LocalBranchesAsync(repo));

        // The service itself never forces: without caseOnly Git refuses, and nothing changes.
        var service = new GitBranchChangeService(new GitProcessRunner());
        var refused = await Assert.ThrowsAsync<GitCommandException>(() => service.RenameAsync(repo.Root, "topic", "main", caseOnly: false, repo.Executable));
        Assert.True(refused.IsRefusal);
        Assert.Contains("already exists", refused.Details);
        Assert.Equal(mainTip, (await repo.GitAsync("rev-parse", "main")).Trim());
    }

    [Fact]
    public async Task A_branch_checked_out_in_another_worktree_is_renamed_and_that_worktree_follows()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var linked = Path.Combine(Path.GetTempPath(), $"gitgui-it-wt-{Guid.NewGuid():N}");
        await repo.GitAsync("worktree", "add", "-q", "-b", "elsewhere", linked);
        try
        {
            var stack = new RealStack();
            await stack.OpenAsync(repo.Root);

            var outcome = await RenameAsync(stack, repo, "elsewhere", "moved");

            Assert.True(outcome.IsSuccess, outcome.Message);
            var shown = await new GitProcessRunner().RunAsync(repo.Executable.ExecutablePath, linked, ["branch", "--show-current"]);
            Assert.Equal("moved", shown.StandardOutput.Trim());
            Assert.Contains("[moved]", await repo.GitAsync("worktree", "list"));
        }
        finally
        {
            await repo.TryGitAsync("worktree", "remove", "--force", linked);
        }
    }

    [Fact]
    public async Task The_branch_being_rebased_here_is_refused_up_front()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await ConflictingBranchAsync(repo, "topic");
        await StopRebaseAsync(repo, "topic");
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(repo.Root);
        Assert.Equal(GitOperationKind.Rebase, snapshot.Status.InProgressOperation);

        var outcome = await RenameAsync(stack, repo, "topic", "topic-2");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("'topic' is being rebased", outcome.Message);
        Assert.Contains("topic", await LocalBranchesAsync(repo));
    }

    [Fact]
    public async Task The_branch_being_rebased_in_another_worktree_is_a_warning_with_gits_reason()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await ConflictingBranchAsync(repo, "topic");
        var linked = Path.Combine(Path.GetTempPath(), $"gitgui-it-wt-{Guid.NewGuid():N}");
        await repo.GitAsync("worktree", "add", "-q", linked, "topic");
        try
        {
            var stopped = await new GitProcessRunner().RunAsync(repo.Executable.ExecutablePath, linked, ["rebase", "main"]);
            Assert.NotEqual(0, stopped.ExitCode);
            var stack = new RealStack();
            await stack.OpenAsync(repo.Root);

            var outcome = await RenameAsync(stack, repo, "topic", "topic-2");

            Assert.Equal(OperationStatus.Rejected, outcome.Status);
            Assert.Contains("nothing was changed", outcome.Message);
            Assert.Contains("rebased", outcome.Details);
            Assert.Contains("topic", await LocalBranchesAsync(repo));
        }
        finally
        {
            await new GitProcessRunner().RunAsync(repo.Executable.ExecutablePath, linked, ["rebase", "--abort"]);
            await repo.TryGitAsync("worktree", "remove", "--force", linked);
        }
    }
}
