using GitGui.App.ViewModels;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Delete and force delete: the loss read, the two dialogs, "Delete anyway…" and the workflow.</summary>
public sealed class BranchDeleteTests
{
    private const string TopicTip = "abcdef0123456789abcdef0123456789abcdef01";

    private readonly Ui _ui = new();

    private static GitBranch Branch(string name, bool current = false, string? worktree = null, string tip = "1234567890abcdef", string? upstream = null) =>
        new(name, "refs/heads/" + name, tip) { IsCurrent = current, WorktreePath = worktree, Upstream = upstream };

    private async Task OpenAsync(params GitBranch[] branches)
    {
        _ui.H.Git.Branches.AddRange(branches.Length == 0 ? [Branch("main", current: true), Branch("topic", tip: TopicTip, upstream: "origin/topic")] : branches);
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Local.Count > 0);
    }

    private BranchRowViewModel Row(string name) => _ui.Branches.Local.Single(r => r.Name == name);

    private Task<BranchDeleteResult> DirectAsync(string name, string tip, bool force = false)
    {
        var snapshot = _ui.H.Sessions.Current!;
        return _ui.H.BranchDeletes.DeleteAsync(new DeleteBranchRequest(snapshot.Session.Id, snapshot.Revision, name, tip, force));
    }

    // Starts the request; it waits on the dialog, so it is not awaited here.
    private DialogViewModel Ask(string name)
    {
        _ = _ui.BranchDelete.RequestCommand.ExecuteAsync(Row(name));
        return Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
    }

    private static BranchDeleteForm Form(DialogViewModel dialog) => Assert.IsType<BranchDeleteForm>(dialog.Body);

    private static DialogButton Action(DialogViewModel dialog) => dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed);

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    [Fact]
    public async Task With_nothing_lost_it_is_todays_plain_dialog_with_the_command_tip_and_how_to_restore_it()
    {
        await OpenAsync();

        var dialog = Ask("topic");

        Assert.Equal([("topic", TopicTip)], _ui.H.Git.OnlyHereCalls);
        Assert.True(dialog.IsDanger);
        Assert.Equal("Delete branch topic?", dialog.Title);
        Assert.Equal("Tip abcdef01", dialog.Subtitle);
        Assert.Equal("git branch -d -- topic", dialog.Command);
        Assert.False(Form(dialog).HasBody);
        Assert.Contains(dialog.Callouts, callout => callout.IsDanger && callout.Text.StartsWith("The branch name is removed.", StringComparison.Ordinal));
        Assert.Contains(dialog.Callouts, callout => callout.IsInfo && callout.Text == $"To restore it afterwards: git branch topic {TopicTip}");
        Assert.Equal(["Cancel", "Delete branch"], dialog.Buttons.Select(button => button.Label));
        Assert.True(Action(dialog).IsDanger);
        Assert.Empty(_ui.H.Git.DeleteCalls);
    }

    [Fact]
    public async Task The_dialog_shows_its_loading_state_until_the_read_answers_and_closing_it_cancels_the_read()
    {
        await OpenAsync();
        var held = new TaskCompletionSource();
        var cancelled = false;
        _ui.H.Git.OnlyHereHook = async token =>
        {
            await using var registration = token.Register(() => cancelled = true);
            await held.Task.WaitAsync(token);
        };

        var dialog = Ask("topic");

        Assert.True(Form(dialog).IsLoading);
        Assert.True(Form(dialog).HasBody);
        Assert.Equal("Checking which commits only topic has…", Form(dialog).LoadingLine);
        Assert.Equal("Delete branch topic?", dialog.Title);
        Assert.Null(dialog.Command);
        Assert.Empty(dialog.Callouts);
        Assert.False(Action(dialog).Command.CanExecute(null));

        Choose(dialog, "cancel");
        await Ui.UntilAsync(() => cancelled);
        Assert.Empty(_ui.H.Git.DeleteCalls);
        Assert.Empty(_ui.H.Git.ForceDeleteCalls);
    }

    [Fact]
    public async Task Commits_only_here_give_the_force_dialog_with_ten_of_them_then_and_n_more()
    {
        await OpenAsync();
        _ui.H.Git.LoseOnDelete("topic", 22);

        var dialog = Ask("topic");
        var form = Form(dialog);

        Assert.Equal("Force delete topic?", dialog.Title);
        Assert.True(dialog.IsDanger);
        Assert.Equal("Tip abcdef01", dialog.Subtitle);
        Assert.Equal("git branch -D -- topic", dialog.Command);
        Assert.True(form.IsForce);
        Assert.Equal("These 22 commits are on no other branch, tag or remote branch. Deleting the branch leaves them unreachable.", form.LossCallout!.Text);
        Assert.True(form.LossCallout.IsDanger);
        Assert.Equal(10, form.Commits.Count);
        Assert.Equal("and 12 more", form.More);
        var info = Assert.Single(dialog.Callouts);
        Assert.True(info.IsInfo);
        Assert.Equal(
            $"To restore it afterwards: git branch topic {TopicTip}. This works until Git's cleanup removes unreachable commits (by default after 2 weeks or more). Its upstream setting is removed; origin/topic is not touched.",
            info.Text);
        Assert.Equal(["Cancel", "Force delete"], dialog.Buttons.Select(button => button.Label));
        Assert.True(Action(dialog).IsDanger);
    }

    [Fact]
    public async Task One_commit_and_no_upstream_are_worded_for_what_they_are()
    {
        await OpenAsync(Branch("main", current: true), Branch("solo", tip: TopicTip));
        _ui.H.Git.LoseOnDelete("solo", 1);

        var dialog = Ask("solo");

        Assert.Equal("This commit is on no other branch, tag or remote branch. Deleting the branch leaves it unreachable.", Form(dialog).LossCallout!.Text);
        Assert.Single(Form(dialog).Commits);
        Assert.Null(Form(dialog).More);
        Assert.DoesNotContain("upstream", Assert.Single(dialog.Callouts).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Confirming_the_force_dialog_runs_branch_D_and_the_toast_counts_what_became_unreachable()
    {
        await OpenAsync();
        _ui.H.Git.LoseOnDelete("topic", 3);

        Choose(Ask("topic"), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Git.ForceDeleteCalls.Count == 1 && _ui.State.Message?.StartsWith("Deleted", StringComparison.Ordinal) == true);

        Assert.Empty(_ui.H.Git.DeleteCalls);
        Assert.Equal($"Deleted branch topic (it pointed at abcdef01; 3 commits now unreachable). To get it back, run: git branch topic {TopicTip}", _ui.State.Message);
        await Ui.UntilAsync(() => _ui.Branches.Local.Count == 1);
    }

    [Fact]
    public async Task Confirming_the_plain_dialog_deletes_reports_the_tip_and_reloads_the_open_list()
    {
        await OpenAsync();

        Choose(Ask("topic"), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Git.DeleteCalls.Count == 1 && _ui.State.Message?.StartsWith("Deleted", StringComparison.Ordinal) == true);

        Assert.Equal(["topic"], _ui.H.Git.DeleteCalls);
        Assert.Empty(_ui.H.Git.ForceDeleteCalls);
        Assert.Equal($"Deleted branch topic (it pointed at abcdef01). To get it back, run: git branch topic {TopicTip}", _ui.State.Message);
        await Ui.UntilAsync(() => _ui.Branches.Local.Count == 1);
        Assert.True(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task Git_refusing_the_plain_delete_is_a_warning_whose_delete_anyway_opens_the_force_dialog()
    {
        await OpenAsync();
        _ui.H.Git.DeleteFailure = new GitCommandException("Git did not delete 'topic', so nothing was changed.", new GitCommandResult(1, "", "error: the branch 'topic' is not fully merged"), isRefusal: true);

        Choose(Ask("topic"), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is { IsWarning: true });

        var toast = _ui.Overlay.Toast!;
        Assert.Contains("nothing was changed", toast.Message);
        Assert.Contains("not fully merged", toast.Details);
        Assert.Equal(2, _ui.Branches.Local.Count);
        var anyway = Assert.IsType<ToastAction>(toast.Action);
        Assert.Equal("Delete anyway…", anyway.Label);

        anyway.Command.Execute(anyway.Parameter);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Title: "Force delete topic?" } dialog && !Form(dialog).IsLoading);
        var force = _ui.Overlay.Dialog!;
        Assert.Equal("git branch -D -- topic", force.Command);
        Assert.Equal(
            "Every commit on topic is also on another branch, tag or remote branch, so none become unreachable. Git refused the plain delete because topic is not merged into its upstream or the branch you are on.",
            Form(force).LossCallout!.Text);
        Assert.DoesNotContain("cleanup", Assert.Single(force.Callouts).Text, StringComparison.Ordinal);

        Choose(force, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Git.ForceDeleteCalls.Count == 1);
        await Ui.UntilAsync(() => _ui.State.Message == $"Deleted branch topic (it pointed at abcdef01). To get it back, run: git branch topic {TopicTip}");
    }

    [Fact]
    public async Task A_refused_prechecked_delete_offers_no_delete_anyway()
    {
        await OpenAsync();
        var dialog = Ask("topic");
        _ui.H.Git.Branches[1] = _ui.H.Git.Branches[1] with { TipId = "0000000000000000" };

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is { IsWarning: true });

        Assert.Contains("has moved", _ui.Overlay.Toast!.Message);
        Assert.Null(_ui.Overlay.Toast.Action);
    }

    [Fact]
    public async Task A_loss_that_cannot_be_read_keeps_the_plain_dialog_and_says_so()
    {
        await OpenAsync();
        _ui.H.Git.OnlyHereFailure = new GitCommandException("Unable to read which commits only this branch has.", new GitCommandResult(128, "", "fatal: bad object"));

        var dialog = Ask("topic");

        Assert.Equal("git branch -d -- topic", dialog.Command);
        Assert.Contains(dialog.Callouts, callout => callout.Kind == CalloutKind.Warn && callout.Text == "Which commits only topic has could not be read. Unable to read which commits only this branch has.");
        Assert.True(Action(dialog).Command.CanExecute(null));
    }

    [Fact]
    public async Task Cancelling_or_dismissing_deletes_nothing()
    {
        await OpenAsync();
        _ui.H.Git.LoseOnDelete("topic", 2);

        Choose(Ask("topic"), "cancel");
        await Ui.UntilAsync(() => _ui.BranchDelete.RequestCommand.CanExecute(Row("topic")));
        Ask("topic");
        _ui.Overlay.DismissCommand.Execute(null);
        await Task.Delay(20);

        Assert.Empty(_ui.H.Git.DeleteCalls);
        Assert.Empty(_ui.H.Git.ForceDeleteCalls);
    }

    [Fact]
    public async Task A_branch_that_moves_while_the_dialog_is_open_is_not_deleted()
    {
        await OpenAsync();
        var dialog = Ask("topic");
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("x.txt"));
        await _ui.Bar.RefreshCommand.ExecuteAsync(null);

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.State.Message?.Contains("updated after you reviewed", StringComparison.Ordinal) == true);

        Assert.Empty(_ui.H.Git.DeleteCalls);
    }

    [Fact]
    public async Task The_current_branch_remote_branches_and_other_worktrees_cannot_be_requested()
    {
        await OpenAsync(Branch("main", current: true), Branch("wt", worktree: @"C:\work\wt"), Branch("topic"));

        Assert.False(_ui.BranchDelete.RequestCommand.CanExecute(Row("main")));
        Assert.False(_ui.BranchDelete.RequestCommand.CanExecute(Row("wt")));
        Assert.False(_ui.BranchDelete.RequestCommand.CanExecute(null));
        Assert.True(_ui.BranchDelete.RequestCommand.CanExecute(Row("topic")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_workflow_refuses_the_current_branch_and_other_worktrees_plain_or_forced(bool force)
    {
        await OpenAsync(Branch("main", current: true), Branch("wt", worktree: @"C:\work\wt"));

        var current = await DirectAsync("main", "1234567890abcdef", force);
        var elsewhere = await DirectAsync("wt", "1234567890abcdef", force);

        Assert.Contains("branch you are on", current.Outcome.Message);
        Assert.Contains(@"C:\work\wt", elsewhere.Outcome.Message);
        Assert.False(current.GitRefused);
        Assert.False(elsewhere.GitRefused);
        Assert.Empty(_ui.H.Git.DeleteCalls);
        Assert.Empty(_ui.H.Git.ForceDeleteCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_branch_that_moved_since_it_was_chosen_is_not_deleted(bool force)
    {
        await OpenAsync();

        var result = await DirectAsync("topic", "0000000000000000", force);

        Assert.Equal(OperationStatus.Rejected, result.Outcome.Status);
        Assert.Contains("has moved", result.Outcome.Message);
        Assert.Empty(_ui.H.Git.DeleteCalls);
        Assert.Empty(_ui.H.Git.ForceDeleteCalls);
    }

    [Fact]
    public async Task A_vanished_branch_is_refused()
    {
        await OpenAsync();
        _ui.H.Git.Branches.RemoveAll(b => b.Name == "topic");

        var result = await DirectAsync("topic", TopicTip);

        Assert.Contains("no longer exists", result.Outcome.Message);
    }

    [Fact]
    public async Task The_force_plan_rereads_the_loss_under_the_lock_and_the_load_reads_without_it()
    {
        await OpenAsync();
        _ui.H.Git.LoseOnDelete("topic", 4);

        var read = await _ui.H.BranchDeletes.LoadLossAsync(_ui.H.Sessions.Current!, "topic", TopicTip);
        Assert.Equal(4, read.Loss!.Count);
        Assert.False(_ui.State.IsBusy);
        _ui.H.Git.OnlyHereCalls.Clear();

        var result = await DirectAsync("topic", TopicTip, force: true);

        Assert.True(result.Outcome.IsSuccess);
        Assert.Equal("Force delete branch", result.Outcome.Operation);
        Assert.Equal([("topic", TopicTip)], _ui.H.Git.OnlyHereCalls);
        Assert.Contains("4 commits now unreachable", result.Outcome.Message);
        Assert.Equal(["topic"], _ui.H.Git.ForceDeleteCalls);
    }

    [Fact]
    public async Task A_git_refusal_of_the_write_is_marked_so_the_force_delete_can_be_offered()
    {
        await OpenAsync();
        _ui.H.Git.DeleteFailure = new GitCommandException("Git did not delete 'topic', so nothing was changed.", new GitCommandResult(1, "", "error: not fully merged"), isRefusal: true);

        var result = await DirectAsync("topic", TopicTip);

        Assert.Equal(OperationStatus.Rejected, result.Outcome.Status);
        Assert.True(result.GitRefused);
        Assert.Contains("not fully merged", result.Outcome.Details);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "; 1 commit now unreachable")]
    [InlineData(3, "; 3 commits now unreachable")]
    public void The_toast_names_the_tip_the_unreachable_commits_and_the_restore_command(int unreachable, string lost)
    {
        var request = new DeleteBranchRequest(Guid.Empty, 1, "feature/x", TopicTip, Force: true);

        Assert.Equal(
            $"Deleted branch feature/x (it pointed at abcdef01{lost}). To get it back, run: git branch feature/x {TopicTip}",
            BranchDeleteWorkflow.Deleted(request, unreachable));
    }
}
