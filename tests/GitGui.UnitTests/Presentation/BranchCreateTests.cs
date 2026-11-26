using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class BranchCreateTests
{
    private readonly Ui _ui = new();

    private static GitBranch Branch(string name, bool current = false) =>
        new(name, "refs/heads/" + name, "1234567890abcdef") { IsCurrent = current };

    private async Task OpenAsync(GitRepositoryStatus? status = null)
    {
        _ui.H.Git.Branches.AddRange([Branch("main", current: true), Branch("topic")]);
        _ui.H.Git.AddRepository(Harness.RepoA, status ?? Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Local.Count > 0);
    }

    private Task<OperationOutcome> CreateDirectAsync(string name, bool switchToIt = true)
    {
        var snapshot = _ui.H.Sessions.Current!;
        return _ui.H.BranchChanges.CreateAsync(new CreateBranchRequest(snapshot.Session.Id, snapshot.Revision, name, switchToIt));
    }

    [Fact]
    public async Task Creating_with_the_default_switches_to_the_new_branch_and_closes_the_picker()
    {
        await OpenAsync();
        _ui.BranchActions.NewBranchName = "  feature/new  ";

        await _ui.BranchActions.CreateCommand.ExecuteAsync(null);

        Assert.Equal([("feature/new", true)], _ui.H.Git.CreateCalls);
        Assert.Equal("Created and switched to feature/new", _ui.State.Message);
        Assert.False(_ui.Branches.IsOpen);
        Assert.Equal(string.Empty, _ui.BranchActions.NewBranchName);
    }

    [Fact]
    public async Task Creating_without_switching_says_where_you_still_are()
    {
        await OpenAsync();
        _ui.BranchActions.SwitchToNew = false;
        _ui.BranchActions.NewBranchName = "keep-here";

        await _ui.BranchActions.CreateCommand.ExecuteAsync(null);

        Assert.Equal([("keep-here", false)], _ui.H.Git.CreateCalls);
        Assert.Contains("still on 'main'", _ui.State.Message);
    }

    [Fact]
    public async Task A_branch_created_without_switching_appears_when_the_picker_is_opened_again()
    {
        await OpenAsync();
        _ui.BranchActions.SwitchToNew = false;
        _ui.BranchActions.NewBranchName = "fresh";
        await _ui.BranchActions.CreateCommand.ExecuteAsync(null);
        _ui.H.Git.Branches.Add(Branch("fresh"));

        _ui.Branches.IsOpen = true;

        await Ui.UntilAsync(() => _ui.Branches.Local.Any(b => b.Name == "fresh"));
    }

    [Fact]
    public async Task Creating_with_local_changes_says_they_stay()
    {
        await OpenAsync(Harness.Status(Harness.Modified("a.txt")));

        var outcome = await CreateDirectAsync("feature");

        Assert.Equal("Created and switched to feature · your 1 change came with you", outcome.Message);
    }

    [Fact]
    public async Task The_button_needs_a_name_and_an_idle_window()
    {
        await OpenAsync();

        Assert.False(_ui.BranchActions.CreateCommand.CanExecute(null));
        _ui.BranchActions.NewBranchName = "x";
        Assert.True(_ui.BranchActions.CreateCommand.CanExecute(null));
        _ui.BranchActions.NewBranchName = "   ";
        Assert.False(_ui.BranchActions.CreateCommand.CanExecute(null));
    }

    [Fact]
    public async Task An_invalid_name_is_explained_inline_and_git_is_not_asked()
    {
        await OpenAsync();
        _ui.H.Git.InvalidBranchNames.Add("bad name");
        _ui.BranchActions.NewBranchName = "bad name";

        await _ui.BranchActions.CreateCommand.ExecuteAsync(null);

        Assert.Empty(_ui.H.Git.CreateCalls);
        Assert.Contains("not a valid branch name", _ui.State.Message);
        Assert.True(_ui.Branches.IsOpen);
        Assert.Equal("bad name", _ui.BranchActions.NewBranchName);
    }

    [Fact]
    public async Task An_existing_name_is_refused_and_nothing_is_overwritten()
    {
        await OpenAsync();

        var outcome = await CreateDirectAsync("topic");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("already exists", outcome.Message);
        Assert.Empty(_ui.H.Git.CreateCalls);
    }

    [Fact]
    public async Task An_unborn_repository_explains_a_first_commit_is_needed()
    {
        var status = Harness.Status();
        await OpenAsync(status with { Branch = status.Branch with { IsUnborn = true } });

        var outcome = await CreateDirectAsync("feature");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("first commit", outcome.Message);
        Assert.Empty(_ui.H.Git.CreateCalls);
    }

    [Fact]
    public async Task A_merge_in_progress_blocks_create_and_switch_but_not_create_alone()
    {
        await OpenAsync(Harness.Status() with { InProgressOperation = GitOperationKind.Merge });

        var blocked = await CreateDirectAsync("one", switchToIt: true);
        var allowed = await CreateDirectAsync("two", switchToIt: false);

        Assert.Equal(OperationStatus.Rejected, blocked.Status);
        Assert.True(allowed.IsSuccess, allowed.Message);
        Assert.Equal([("two", false)], _ui.H.Git.CreateCalls);
    }

    [Fact]
    public async Task A_git_failure_is_reported_and_the_name_is_kept()
    {
        await OpenAsync();
        _ui.H.Git.CreateFailure = new GitCommandException("Git could not create the branch 'x'. Nothing was changed.", new GitCommandResult(128, "", "fatal"));
        _ui.BranchActions.NewBranchName = "x";

        await _ui.BranchActions.CreateCommand.ExecuteAsync(null);

        Assert.Contains("Nothing was changed", _ui.State.Message);
        Assert.Equal("x", _ui.BranchActions.NewBranchName);
    }
}
