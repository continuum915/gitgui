using GitGui.App.ViewModels;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class BranchSwitchTests
{
    private readonly Ui _ui = new();

    private static GitBranch Branch(string name, bool current = false, bool remote = false, string? worktree = null) =>
        new(name, (remote ? "refs/remotes/" : "refs/heads/") + name, "1234567890abcdef")
        {
            IsRemote = remote,
            IsCurrent = current,
            WorktreePath = worktree
        };

    private async Task OpenAsync(GitRepositoryStatus? status = null, params GitBranch[] branches)
    {
        _ui.H.Git.Branches.AddRange(branches.Length == 0 ? [Branch("main", current: true), Branch("topic")] : branches);
        _ui.H.Git.AddRepository(Harness.RepoA, status ?? Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Local.Count > 0);
    }

    private BranchRowViewModel Row(string name) => _ui.Branches.Local.Single(r => r.Name == name);

    private Task SwitchAsync(string name) => _ui.BranchActions.SwitchCommand.ExecuteAsync(Row(name));

    [Fact]
    public async Task Switching_calls_git_closes_the_picker_and_reports_it()
    {
        await OpenAsync();

        await SwitchAsync("topic");

        Assert.Equal(["topic"], _ui.H.Git.SwitchCalls);
        Assert.False(_ui.Branches.IsOpen);
        Assert.Equal("Switched to topic", _ui.State.Message);
    }

    [Fact]
    public async Task Switching_with_local_changes_says_they_came_along()
    {
        await OpenAsync(Harness.Status(Harness.Modified("a.txt"), Harness.Modified("b.txt")));

        await SwitchAsync("topic");

        Assert.Equal("Switched to topic · your 2 changes came with you", _ui.State.Message);
    }

    [Fact]
    public async Task A_branch_checked_out_in_another_worktree_is_refused_with_its_path()
    {
        await OpenAsync(null, Branch("main", current: true), Branch("wt", worktree: @"C:\work\wt"));

        Assert.False(_ui.BranchActions.SwitchCommand.CanExecute(Row("wt")));
        var outcome = await _ui.H.BranchChanges.SwitchAsync(new(_ui.H.Sessions.Current!.Session.Id, _ui.H.Sessions.Current.Revision, "wt"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains(@"C:\work\wt", outcome.Message);
        Assert.Empty(_ui.H.Git.SwitchCalls);
    }

    [Fact]
    public async Task The_current_branch_and_remote_branches_cannot_be_switched_to()
    {
        await OpenAsync(null, Branch("main", current: true), Branch("origin/main", remote: true));

        Assert.False(_ui.BranchActions.SwitchCommand.CanExecute(Row("main")));
        Assert.False(_ui.BranchActions.SwitchCommand.CanExecute(_ui.Branches.Remote[0]));
        Assert.False(_ui.BranchActions.SwitchCommand.CanExecute(null));
        var outcome = await _ui.H.BranchChanges.SwitchAsync(new(_ui.H.Sessions.Current!.Session.Id, _ui.H.Sessions.Current.Revision, "main"));
        Assert.Contains("already checked out", outcome.Message);
    }

    [Theory]
    [InlineData(GitOperationKind.Merge)]
    [InlineData(GitOperationKind.Rebase)]
    [InlineData(GitOperationKind.CherryPick)]
    public async Task A_repository_in_the_middle_of_an_operation_is_refused(GitOperationKind kind)
    {
        await OpenAsync(Harness.Status() with { InProgressOperation = kind });

        await SwitchAsync("topic");

        Assert.Empty(_ui.H.Git.SwitchCalls);
        Assert.Contains("in progress", _ui.State.Message);
        Assert.True(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task A_branch_that_vanished_is_refused_without_calling_git()
    {
        await OpenAsync();
        _ui.H.Git.Branches.RemoveAll(b => b.Name == "topic");

        await SwitchAsync("topic");

        Assert.Empty(_ui.H.Git.SwitchCalls);
        Assert.Contains("no longer exists", _ui.State.Message);
    }

    [Fact]
    public async Task A_refusal_from_git_is_reported_and_the_picker_stays_open()
    {
        await OpenAsync();
        _ui.H.Git.SwitchFailure = new GitCommandException("Git refused to switch to 'topic', so nothing was changed.", new GitCommandResult(1, "", "error: local changes would be overwritten"));

        await SwitchAsync("topic");

        Assert.Contains("nothing was changed", _ui.State.Message);
        Assert.True(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task A_switch_requested_for_an_old_revision_is_rejected()
    {
        await OpenAsync();
        var snapshot = _ui.H.Sessions.Current!;
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("x.txt"));
        await _ui.Bar.RefreshCommand.ExecuteAsync(null);

        var outcome = await _ui.H.BranchChanges.SwitchAsync(new(snapshot.Session.Id, snapshot.Revision, "topic"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Empty(_ui.H.Git.SwitchCalls);
    }

    [Fact]
    public async Task A_busy_window_blocks_switching()
    {
        await OpenAsync();
        var gate = new TaskCompletionSource();
        _ui.H.Git.FetchHook = _ => gate.Task;

        var fetch = _ui.Remote.FetchCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.State.IsBusy);

        Assert.False(_ui.BranchActions.SwitchCommand.CanExecute(Row("topic")));
        gate.SetResult();
        await fetch;
    }

    [Fact]
    public async Task The_commit_draft_survives_a_switch()
    {
        await OpenAsync(Harness.Status(Harness.StagedModified("a.txt")));
        _ui.Commit.Summary = "work in progress";
        await Ui.UntilAsync(() => _ui.H.Git.Drafts.ContainsKey(Harness.RepoA));

        await SwitchAsync("topic");

        Assert.Equal("work in progress", _ui.Commit.Summary);
        Assert.Equal("work in progress", _ui.H.Git.Drafts[Harness.RepoA].Summary);
    }
}
