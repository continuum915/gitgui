using GitGui.App.Commands;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class RemoteViewModelTests
{
    private readonly Ui _ui = new();

    [Fact]
    public async Task Fetch_is_unavailable_without_a_repository_and_explains_why()
    {
        Assert.False(_ui.Remote.FetchCommand.CanExecute(null));
        Assert.Equal("Open a repository first.", _ui.Remote.Hint);

        await _ui.H.OpenAAsync();

        Assert.True(_ui.Remote.FetchCommand.CanExecute(null));
        Assert.Null(_ui.Remote.Hint);
    }

    [Fact]
    public async Task Executing_fetch_runs_it_and_shows_the_outcome()
    {
        await _ui.H.OpenAAsync();

        await _ui.Remote.FetchCommand.ExecuteAsync(null);

        Assert.Equal(1, _ui.H.Git.FetchCalls);
        Assert.Equal("Fetched origin · no new commits", _ui.State.Message);
        Assert.False(_ui.State.IsError);
    }

    [Fact]
    public async Task A_fetch_failure_is_shown_as_an_error_with_details()
    {
        await _ui.H.OpenAAsync();
        _ui.H.Git.FetchFailure = new GitGui.Domain.Git.GitCommandException(
            "Fetch failed: the remote could not be reached.",
            new GitGui.Domain.Git.GitCommandResult(128, "fatal: unable to access 'https://host/x.git/'", string.Empty));

        await _ui.Remote.FetchCommand.ExecuteAsync(null);

        Assert.True(_ui.State.IsError);
        Assert.Contains("could not be reached", _ui.State.Message);
        Assert.True(_ui.State.HasDetails);
    }

    [Fact]
    public async Task Fetch_is_disabled_while_another_operation_runs()
    {
        await _ui.H.OpenAAsync();

        using (_ui.H.Coordinator.TryBegin("other"))
        {
            Assert.False(_ui.Remote.FetchCommand.CanExecute(null));
            Assert.Equal("Another operation is running.", _ui.Remote.Hint);
        }

        Assert.True(_ui.Remote.FetchCommand.CanExecute(null));
    }

    private async Task OpenWithUpstreamAsync(int behind)
    {
        _ui.H.Git.AddRepository(
            Harness.RepoA,
            new GitGui.Domain.Git.GitRepositoryStatus(new("main", "origin/main", 0, behind), [], false));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    [Fact]
    public async Task Pull_label_shows_how_many_commits_are_waiting_and_pull_runs()
    {
        await OpenWithUpstreamAsync(behind: 3);

        Assert.Equal("Pull ↓3", _ui.Remote.PullLabel);
        Assert.True(_ui.Remote.PullCommand.CanExecute(null));

        await _ui.Remote.PullCommand.ExecuteAsync(null);

        Assert.Equal(1, _ui.H.Git.PullCalls);
        Assert.Contains("(fast-forward)", _ui.State.Message);
    }

    [Fact]
    public async Task Pull_is_disabled_without_an_upstream_and_says_why()
    {
        await _ui.H.OpenAAsync();

        Assert.False(_ui.Remote.PullCommand.CanExecute(null));
        Assert.Contains("no upstream", _ui.Remote.PullHint);
        Assert.Equal("Pull", _ui.Remote.PullLabel);
        Assert.True(_ui.Remote.FetchCommand.CanExecute(null));
    }

    private async Task OpenAsync(GitGui.Domain.Git.GitRepositoryBranchStatus branch)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, new GitGui.Domain.Git.GitRepositoryStatus(branch, [], false));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    [Fact]
    public async Task Push_label_counts_local_commits_and_push_runs()
    {
        await OpenAsync(new("main", "origin/main", 2, 0));

        Assert.Equal(("Push", "2", true), (_ui.Remote.PushLabel, _ui.Remote.PushBadge, _ui.Remote.HasPushBadge));

        await _ui.Remote.PushCommand.ExecuteAsync(null);

        Assert.Single(_ui.H.Git.PushCalls);
        Assert.Equal("Pushed 2 commits to origin/main", _ui.State.Message);
    }

    [Fact]
    public async Task A_branch_without_an_upstream_offers_publish()
    {
        await OpenAsync(new("topic", null, 0, 0));

        Assert.Equal("Publish", _ui.Remote.PushLabel);
        Assert.True(_ui.Remote.PushCommand.CanExecute(null));
    }

    [Fact]
    public async Task Push_is_disabled_when_there_is_nothing_to_push_and_says_why()
    {
        await OpenAsync(new("main", "origin/main", 0, 0));

        Assert.False(_ui.Remote.PushCommand.CanExecute(null));
        Assert.Contains("Nothing to push", _ui.Remote.PushHint);
        Assert.Equal("Push", _ui.Remote.PushLabel);
    }

    // Starts the command with Git held after the given reports and waits until the status bar shows <text>. Without a UI
    // context Progress<T> posts each report to the thread pool, so only a single report has a known last text here.
    private async Task<Task> HoldAsync(AsyncActionCommand command, string? text, params GitProgress[] reports)
    {
        var hold = new RemoteHold(reports);
        _ui.H.Git.RemoteHook = hold.HoldAsync;
        var running = command.ExecuteAsync(null);
        await Ui.UntilAsync(() => hold.Holding && (text is null || _ui.StatusBar.Progress.Text == text));
        return running;
    }

    [Fact]
    public async Task Fetch_progress_reaches_the_status_bar_and_a_cancelled_fetch_offers_fetch()
    {
        await OpenAsync(new("main", "origin/main", 0, 0));

        var fetch = await HoldAsync(_ui.Remote.FetchCommand, "Fetch · Receiving objects 42% (254/606)", RemoteHold.Receiving);
        Assert.True(_ui.StatusBar.Progress.HasPercent);
        Assert.Equal(42, _ui.StatusBar.Progress.Percent);

        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        await fetch;

        Assert.StartsWith("Fetch was cancelled. Your branches and files are unchanged", _ui.Overlay.Toast!.Message);
        Assert.True(_ui.Overlay.Toast.IsWarning);
        Assert.Equal("Fetch", _ui.Overlay.Toast.Action!.Label);
        Assert.Same(_ui.Remote.FetchCommand, _ui.Overlay.Toast.Action.Command);
        Assert.Equal(string.Empty, _ui.StatusBar.Progress.Text);
        Assert.Null(_ui.State.Progress);
    }

    [Fact]
    public async Task A_push_cancelled_after_sending_everything_offers_fetch_and_one_cancelled_before_does_not()
    {
        await OpenAsync(new("main", "origin/main", 1, 0));

        var early = await HoldAsync(_ui.Remote.PushCommand, "Push · Writing objects 33% (1/3)", RemoteHold.Writing(33));
        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        await early;
        Assert.Equal("Push was cancelled. Nothing changed on origin.", _ui.Overlay.Toast!.Message);
        Assert.False(_ui.Overlay.Toast.HasAction);

        var late = await HoldAsync(_ui.Remote.PushCommand, null, RemoteHold.Writing(100), RemoteHold.ServerResolving);
        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        await late;
        Assert.Equal("Push was cancelled after sending everything. It may already be on origin; Fetch to check.", _ui.Overlay.Toast!.Message);
        Assert.Equal("Fetch", _ui.Overlay.Toast.Action!.Label);
    }

    [Fact]
    public async Task Cancelling_a_pull_while_it_updates_files_asks_and_stop_anyway_stops_it()
    {
        await OpenWithUpstreamAsync(behind: 2);
        var pull = await HoldAsync(_ui.Remote.PullCommand, "Pull · Updating your files 18% (1081/6004)", RemoteHold.UpdatingFiles);

        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.Equal(OperationProgressViewModel.StopTitle, dialog.Title);
        Assert.True(_ui.State.IsBusy);

        dialog.Buttons.Single(button => button.Label == "Stop anyway").Command.Execute(null);
        await pull;

        Assert.Equal("Pull was stopped while updating your files. Some files were written; see Details for how to finish.", _ui.Overlay.Toast!.Message);
        Assert.True(_ui.Overlay.Toast.HasDetails);
        Assert.False(_ui.Overlay.Toast.HasAction);
    }

    [Fact]
    public async Task Keep_going_lets_the_pull_run_on()
    {
        await OpenWithUpstreamAsync(behind: 2);
        var pull = await HoldAsync(_ui.Remote.PullCommand, "Pull · Updating your files 18% (1081/6004)", RemoteHold.UpdatingFiles);

        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        _ui.Overlay.Dialog!.Buttons.Single(button => button.Label == "Keep going").Command.Execute(null);
        await Task.Delay(50);

        Assert.True(_ui.State.IsBusy);
        Assert.False(pull.IsCompleted);
        _ui.H.Coordinator.CancelActive();
        await pull;
    }
}
