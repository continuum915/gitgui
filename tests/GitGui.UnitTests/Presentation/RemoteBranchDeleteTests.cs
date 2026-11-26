using GitGui.App.ViewModels;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Delete on origin…: the REMOTES row menu, the danger dialog, the toasts and the workflow.</summary>
public sealed class RemoteBranchDeleteTests
{
    private const string Tip = "abcdef0123456789abcdef0123456789abcdef01";
    private const string TrackingRef = "refs/remotes/origin/feature/x";

    private readonly Ui _ui = new();

    private static GitBranch Remote(string name, string tip = Tip, string remote = "origin") =>
        new($"{remote}/{name}", $"refs/remotes/{remote}/{name}", tip) { IsRemote = true, Remote = remote, TipSubject = "Banner" };

    private static GitBranch Local(string name, bool current = false, string? upstream = null) =>
        new(name, "refs/heads/" + name, "1234567890abcdef") { IsCurrent = current, Upstream = upstream };

    private async Task OpenAsync(params GitBranch[] branches)
    {
        _ui.H.Git.Branches.AddRange(branches.Length == 0 ? [Local("main", current: true, upstream: "origin/main"), Remote("main", "1234567890abcdef"), Remote("feature/x")] : branches);
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Ui.UntilAsync(() => _ui.SidebarLists.Remotes.Count > 0);
    }

    private SidebarRemoteBranch Row(string fullName) => _ui.SidebarLists.Remotes.SelectMany(group => group.Branches).Single(row => row.FullName == fullName);

    // Starts the request from the row menu; it waits on the dialog, so it is not awaited here.
    private async Task<DialogViewModel> AskAsync(string fullName = "origin/feature/x", bool loaded = true)
    {
        var row = Row(fullName);
        _ = row.Edit!.RemoteDelete.RequestCommand.ExecuteAsync(row.Branch);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        if (loaded)
        {
            await Ui.UntilAsync(() => !Form(dialog).IsLoading);
        }

        return dialog;
    }

    private async Task DismissAsync()
    {
        _ui.Overlay.DismissCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.RemoteBranchDelete.RequestCommand.CanExecute(Row("origin/feature/x").Branch));
    }

    private static RemoteBranchDeleteForm Form(DialogViewModel dialog) => Assert.IsType<RemoteBranchDeleteForm>(dialog.Body);

    private static DialogButton Action(DialogViewModel dialog) => dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed);

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    private Task<RemoteBranchDeleteResult> DirectAsync(string tip = Tip, string remote = "origin")
    {
        var snapshot = _ui.H.Sessions.Current!;
        return _ui.H.RemoteBranchDeletes.DeleteAsync(new RemoteBranchDeleteRequest(snapshot.Session.Id, snapshot.Revision, remote, "feature/x", tip));
    }

    [Fact]
    public async Task The_row_menu_names_the_remote_and_takes_the_remote_tracking_branch()
    {
        await OpenAsync();

        var row = Row("origin/feature/x");

        Assert.Equal("Delete on origin…", row.DeleteOnRemoteLabel);
        Assert.Same(_ui.RemoteBranchDelete, row.Edit!.RemoteDelete);
        Assert.Equal(TrackingRef, row.Branch.FullRef);
        Assert.True(_ui.RemoteBranchDelete.RequestCommand.CanExecute(row.Branch));
        Assert.False(_ui.RemoteBranchDelete.RequestCommand.CanExecute(Local("main")));
        Assert.False(_ui.RemoteBranchDelete.RequestCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_dialog_loads_then_names_the_loss_the_commits_the_command_and_how_to_restore_it()
    {
        await OpenAsync();
        _ui.H.Git.LoseOnDelete(TrackingRef, 12);

        var dialog = await AskAsync();
        var form = Form(dialog);

        Assert.Equal([(TrackingRef, Tip)], _ui.H.Git.OnlyHereCalls);
        Assert.Equal("Delete origin/feature/x?", dialog.Title);
        Assert.True(dialog.IsDanger);
        Assert.Equal("Tip abcdef01", dialog.Subtitle);
        Assert.Equal($"git push --force-with-lease=refs/heads/feature/x:{Tip} --delete origin refs/heads/feature/x", dialog.Command);
        Assert.Equal("These 12 commits are on no other branch, tag or remote branch here. Deleting the branch removes them from origin, and here they become unreachable.", form.LossCallout!.Text);
        Assert.True(form.LossCallout.IsDanger);
        Assert.Equal(10, form.Commits.Count);
        Assert.Equal("and 2 more", form.More);
        var info = Assert.Single(dialog.Callouts);
        Assert.True(info.IsInfo);
        Assert.Equal($"To restore it afterwards: git push origin {Tip}:refs/heads/feature/x. This works while this clone still has the commits (Git's cleanup removes unreachable ones after 2 weeks or more).", info.Text);
        Assert.Equal(["Cancel", "Delete on origin"], dialog.Buttons.Select(button => button.Label));
        Assert.True(Action(dialog).IsDanger);
        Assert.Empty(_ui.H.Git.RemoteDeleteCalls);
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

        var dialog = await AskAsync(loaded: false);

        Assert.True(Form(dialog).IsLoading);
        Assert.Equal("Checking which commits only origin/feature/x has…", Form(dialog).LoadingLine);
        Assert.Null(Form(dialog).LossCallout);
        Assert.Null(dialog.Command);
        Assert.Empty(dialog.Callouts);
        Assert.False(Action(dialog).Command.CanExecute(null));

        Choose(dialog, "cancel");
        await Ui.UntilAsync(() => cancelled);
        Assert.Empty(_ui.H.Git.RemoteDeleteCalls);
    }

    [Fact]
    public async Task Nothing_lost_one_commit_and_an_unreadable_loss_are_worded_for_what_they_are()
    {
        await OpenAsync();
        Assert.Equal("Every commit on origin/feature/x is also on another branch, tag or remote branch here, so no work is lost; only the name is removed from origin.", Form(await AskAsync()).LossCallout!.Text);
        await DismissAsync();

        _ui.H.Git.LoseOnDelete(TrackingRef, 1);
        var one = Form(await AskAsync());
        Assert.Equal("This commit is on no other branch, tag or remote branch here. Deleting the branch removes it from origin, and here it becomes unreachable.", one.LossCallout!.Text);
        Assert.Null(one.More);
        await DismissAsync();

        _ui.H.Git.OnlyHereFailure = new GitCommandException("Unable to read which commits only this branch has.", new GitCommandResult(128, "", "fatal: bad object"));
        var dialog = await AskAsync();
        Assert.StartsWith("Which commits only origin/feature/x has could not be read", Form(dialog).LossCallout!.Text, StringComparison.Ordinal);
        Assert.True(Action(dialog).Command.CanExecute(null)); // warn, don't restrict
    }

    [Theory]
    [InlineData("feature/x", "feature/x", true)]
    [InlineData("main", "feature/x", false)]
    [InlineData(null, "main", true)]
    [InlineData(null, "master", true)]
    [InlineData(null, "feature/x", false)]
    public async Task The_default_branch_gets_a_warning_and_stays_allowed(string? remoteHead, string name, bool warned)
    {
        await OpenAsync(Local("trunk", current: true), Remote(name));
        if (remoteHead is not null)
        {
            _ui.H.Git.DefaultBranches["origin"] = remoteHead;
        }

        var dialog = await AskAsync($"origin/{name}");

        var warning = $"{name} is origin's default branch. New clones, pull requests and builds that use it may break, and many servers refuse to delete it.";
        Assert.Equal(warned, dialog.Callouts.Any(callout => callout.Kind == CalloutKind.Warn && callout.Text == warning));
        Assert.True(Action(dialog).Command.CanExecute(null));
    }

    [Fact]
    public async Task Confirming_deletes_with_the_lease_shows_progress_and_reloads_the_remotes()
    {
        await OpenAsync();
        var held = new TaskCompletionSource();
        _ui.H.Git.RemoteHook = async (progress, _) =>
        {
            progress?.Report(new GitProgress("Checking policy…", null) { Remote = true, RemoteName = "origin" });
            await held.Task;
        };

        Choose(await AskAsync(), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.State.IsBusy && _ui.StatusBar.Progress.Text.Contains("Checking policy", StringComparison.Ordinal));
        Assert.Equal("Delete on origin · origin: Checking policy…", _ui.StatusBar.Progress.Text);
        held.SetResult();
        await Ui.UntilAsync(() => _ui.State.Message?.StartsWith("Deleted", StringComparison.Ordinal) == true);

        Assert.Equal([("origin", "feature/x", Tip)], _ui.H.Git.RemoteDeleteCalls);
        Assert.Equal($"Deleted feature/x on origin (it pointed at abcdef01). To get it back, run: git push origin {Tip}:refs/heads/feature/x", _ui.State.Message);
        Assert.Null(_ui.Overlay.Toast!.Action);
        await Ui.UntilAsync(() => _ui.SidebarLists.Remotes.Single().Branches.Count == 1);
    }

    [Fact]
    public async Task A_local_branch_that_tracks_it_is_named_and_the_toast_offers_stop_tracking()
    {
        await OpenAsync(Local("main", current: true), Local("feature/x", upstream: "origin/feature/x"), Remote("feature/x"));

        var dialog = await AskAsync();
        Assert.EndsWith(" The local feature/x tracks it and stays; Stop tracking is offered afterwards.", Assert.Single(dialog.Callouts).Text, StringComparison.Ordinal);

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast?.Action is not null);
        Assert.Contains("The local feature/x still tracks it.", _ui.Overlay.Toast!.Message);
        var stop = _ui.Overlay.Toast.Action!;
        Assert.Equal("Stop tracking", stop.Label);
        Assert.Same(_ui.BranchUpstream.ShowCommand, stop.Command);

        stop.Command.Execute(stop.Parameter);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchUpstreamForm });
        Assert.Equal("Upstream of feature/x", _ui.Overlay.Dialog!.Title);
        Assert.Contains(_ui.Overlay.Dialog.Buttons, button => button.Label == "Stop tracking");
    }

    [Fact]
    public async Task A_lease_that_no_longer_holds_is_a_warning_that_offers_fetch()
    {
        await OpenAsync();
        _ui.H.Git.RemoteDeleteFailure = new GitCommandException(
            "Delete on origin was refused: the remote branch changed since you last fetched.",
            new GitCommandResult(1, "", " ! [rejected]        feature/x (stale info)"),
            isRefusal: true) { IsStaleLease = true };

        Choose(await AskAsync(), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is { IsWarning: true });

        var toast = _ui.Overlay.Toast!;
        Assert.Equal("Someone pushed to origin/feature/x since the last fetch, so it was not deleted. Fetch to see the new commits, then decide again.", toast.Message);
        Assert.Contains("stale info", toast.Details);
        Assert.Equal("Fetch", toast.Action!.Label);
        Assert.Same(_ui.Remote.FetchCommand, toast.Action.Command);
        await _ui.Remote.FetchCommand.ExecuteAsync(null);
        Assert.Equal(1, _ui.H.Git.FetchCalls);
    }

    [Fact]
    public async Task Cancel_from_the_status_bar_says_the_remote_is_unknown_and_offers_fetch()
    {
        await OpenAsync();
        var hold = new RemoteHold(new GitProgress("Checking policy…", null) { Remote = true, RemoteName = "origin" });
        _ui.H.Git.RemoteHook = hold.HoldAsync;

        Choose(await AskAsync(), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => hold.Holding && _ui.StatusBar.Progress.CancelCommand.CanExecute(null));
        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is { IsWarning: true });

        Assert.Equal("Delete on origin was cancelled. origin may or may not have deleted feature/x yet; Fetch to check.", _ui.Overlay.Toast!.Message);
        Assert.Equal("Fetch", _ui.Overlay.Toast.Action!.Label);
        Assert.False(_ui.H.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task A_lock_file_in_the_way_offers_to_remove_it()
    {
        await OpenAsync();
        const string Lock = "C:/repos/a/.git/refs/remotes/origin/feature/x.lock";
        _ui.H.Git.RemoteDeleteFailure = new GitCommandException(
            "Delete on origin failed: Git found a lock file (.git/refs/remotes/origin/feature/x.lock).",
            new GitCommandResult(1, "", $"error: Unable to create '{Lock}': File exists.")) { LockPath = Lock };

        Choose(await AskAsync(), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is { IsError: true });

        Assert.Equal("Remove lock file…", _ui.Overlay.Toast!.Action!.Label);
        Assert.Equal(Lock, _ui.Overlay.Toast.Action.Parameter);
    }

    [Fact]
    public async Task Cancelling_or_dismissing_the_dialog_deletes_nothing()
    {
        await OpenAsync();

        Choose(await AskAsync(), "cancel");
        await Ui.UntilAsync(() => _ui.RemoteBranchDelete.RequestCommand.CanExecute(Row("origin/feature/x").Branch));
        await AskAsync();
        _ui.Overlay.DismissCommand.Execute(null);
        await Task.Delay(20);

        Assert.Empty(_ui.H.Git.RemoteDeleteCalls);
    }

    [Fact]
    public async Task The_workflow_refuses_a_moved_or_vanished_remote_tracking_branch_and_a_removed_remote_before_Git_runs()
    {
        await OpenAsync();

        var moved = await DirectAsync(tip: "0000000000000000000000000000000000000000");
        Assert.Equal(OperationStatus.Rejected, moved.Outcome.Status);
        Assert.Equal("origin/feature/x moved since you opened the dialog (a fetch brought new commits), so nothing was deleted. Open Delete on origin again to see them.", moved.Outcome.Message);

        _ui.H.Git.Remotes.Clear();
        Assert.Equal("The remote origin is no longer configured here, so nothing was deleted.", (await DirectAsync()).Outcome.Message);

        _ui.H.Git.Remotes.Add("origin");
        _ui.H.Git.Branches.RemoveAll(branch => branch.FullRef == TrackingRef);
        Assert.Equal("origin/feature/x is no longer known here (a fetch may have removed it), so nothing was deleted.", (await DirectAsync()).Outcome.Message);
        Assert.Empty(_ui.H.Git.RemoteDeleteCalls);
    }

    [Fact]
    public async Task The_load_takes_no_lock_and_the_delete_runs_under_it_with_the_tip_as_the_lease()
    {
        await OpenAsync(Local("main", current: true), Local("a", upstream: "origin/feature/x"), Local("b", upstream: "origin/feature/x"), Remote("feature/x"));
        var busyDuringLoad = true;
        _ui.H.Git.OnlyHereHook = _ =>
        {
            busyDuringLoad = _ui.H.Coordinator.IsBusy;
            return Task.CompletedTask;
        };
        var busyDuringDelete = false;
        _ui.H.Git.RemoteHook = (_, _) =>
        {
            busyDuringDelete = _ui.H.Coordinator.IsBusy;
            return Task.CompletedTask;
        };

        var read = await _ui.H.RemoteBranchDeletes.LoadAsync(_ui.H.Sessions.Current!, Remote("feature/x"));
        var result = await DirectAsync();

        Assert.Equal(["a", "b"], read.TrackedBy.Select(branch => branch.Name));
        Assert.False(busyDuringLoad);
        Assert.True(busyDuringDelete);
        Assert.Equal([("origin", "feature/x", Tip)], _ui.H.Git.RemoteDeleteCalls);
        Assert.Equal("Delete on origin", result.Outcome.Operation);
        Assert.Contains("The local a, b still track it.", result.Outcome.Message);
        Assert.False(result.Stale);
    }

    [Fact]
    public void The_stale_info_rejection_is_recognised_as_a_stale_lease()
    {
        var exception = GitGui.Infrastructure.Git.RemoteFailure.For(
            "Delete on origin",
            new GitCommandResult(1, "", "To C:/remotes/origin.git\n ! [rejected]        feature/x (stale info)\nerror: failed to push some refs to 'C:/remotes/origin.git'\n"));

        Assert.True(exception.IsRefusal);
        Assert.True(exception.IsStaleLease);
        Assert.False(GitGui.Infrastructure.Git.RemoteFailure.For("Push", new GitCommandResult(1, "", " ! [rejected] main -> main (fetch first)")).IsStaleLease);
    }
}
