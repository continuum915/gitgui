using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class StatusBarViewModelTests
{
    private readonly Ui _ui = new();

    private Task OpenAsync(string? upstream, int ahead, int behind, params GitFileStatus[] files)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(files) with { Branch = new GitRepositoryBranchStatus("main", upstream, ahead, behind) });
        return _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    [Fact]
    public void Without_a_repository_the_bar_shows_nothing_but_the_busy_slot()
    {
        Assert.False(_ui.StatusBar.HasRepository);
        Assert.Equal(string.Empty, _ui.StatusBar.ChangeSummary);
        Assert.Equal(string.Empty, _ui.StatusBar.Remote);
        Assert.Equal(string.Empty, _ui.StatusBar.Path);
    }

    [Fact]
    public async Task It_shows_branch_ahead_behind_remote_and_path_from_the_real_status()
    {
        await OpenAsync("origin/main", 2, 5);

        Assert.True(_ui.StatusBar.HasRepository);
        Assert.Equal("main", _ui.StatusBar.Branch);
        Assert.True(_ui.StatusBar.HasUpstream);
        Assert.Equal("2", _ui.StatusBar.Ahead);
        Assert.Equal("5", _ui.StatusBar.Behind);
        Assert.Contains("origin/main", _ui.StatusBar.AheadBehindTip);
        Assert.Equal("origin", _ui.StatusBar.Remote);
        Assert.Equal(Harness.RepoA, _ui.StatusBar.Path);
    }

    [Fact]
    public async Task A_branch_without_upstream_says_so_and_hides_ahead_behind()
    {
        await OpenAsync(null, 0, 0);

        Assert.False(_ui.StatusBar.HasUpstream);
        Assert.Equal("no upstream", _ui.StatusBar.Remote);
    }

    [Theory]
    [InlineData(0, 0, 0, "No changes")]
    [InlineData(1, 0, 0, "1 changed file")]
    [InlineData(2, 1, 0, "3 changed files · 1 with staged changes")]
    [InlineData(0, 2, 1, "3 changed files · 2 with staged changes")]
    public async Task The_change_summary_counts_files_and_staged_files(int working, int staged, int conflicts, string expected)
    {
        var files = Enumerable.Range(0, working).Select(i => Harness.Modified($"w{i}.txt"))
            .Concat(Enumerable.Range(0, staged).Select(i => Harness.StagedModified($"s{i}.txt")))
            .Concat(Enumerable.Range(0, conflicts).Select(i => Harness.File($"c{i}.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true)))
            .ToArray();

        await OpenAsync(null, 0, 0, files);

        Assert.Equal(expected, _ui.StatusBar.ChangeSummary);
    }

    [Fact]
    public async Task A_file_with_staged_and_unstaged_edits_counts_once()
    {
        await OpenAsync(null, 0, 0, Harness.File("both.txt", GitFileState.Modified, GitFileState.Modified));

        Assert.Equal("1 changed file · 1 with staged changes", _ui.StatusBar.ChangeSummary);
    }

    [Fact]
    public async Task A_new_snapshot_updates_the_bar()
    {
        await OpenAsync("origin/main", 0, 0);
        var raised = new List<string?>();
        _ui.StatusBar.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt")) with { Branch = new GitRepositoryBranchStatus("main", "origin/main", 1, 0) };

        await _ui.H.Sessions.RefreshAsync();

        Assert.Equal("1", _ui.StatusBar.Ahead);
        Assert.Equal("1 changed file", _ui.StatusBar.ChangeSummary);
        Assert.Contains(nameof(StatusBarViewModel.ChangeSummary), raised);
    }

    [Fact]
    public async Task While_busy_it_names_the_operation_and_cancel_ends_in_a_warning_toast()
    {
        await OpenAsync("origin/main", 0, 0);
        _ui.H.Git.FetchHook = token => Task.Delay(Timeout.Infinite, token);

        var fetch = _ui.Remote.FetchCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.State.IsBusy);

        Assert.Equal("Fetch", _ui.StatusBar.Progress.Text);
        Assert.True(_ui.StatusBar.Progress.CancelCommand.CanExecute(null));

        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        await fetch;

        Assert.False(_ui.State.IsBusy);
        Assert.Equal(string.Empty, _ui.StatusBar.Progress.Text);
        Assert.True(_ui.Overlay.Toast!.IsWarning);
        Assert.Contains("cancel", _ui.Overlay.Toast.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_unexpected_exception_becomes_an_error_toast_with_details()
    {
        _ui.State.Report(new InvalidOperationException("index.lock exists"));

        Assert.True(_ui.Overlay.Toast!.IsError);
        Assert.Contains("index.lock exists", _ui.Overlay.Toast.Message);
        Assert.Contains("InvalidOperationException", _ui.Overlay.Toast.Details);
        Assert.Null(_ui.Overlay.Toast.Lifetime);
    }

    // The status bar while running, case by case.
    public static TheoryData<string, GitProgress?, string, bool> ProgressRows => new()
    {
        { "Fetch", null, "Fetch", false },
        { "Fetch", new GitProgress("Compressing objects", 40) { Done = 2, Total = 5, Remote = true, RemoteName = "origin" }, "Fetch · origin: Compressing objects 40% (2/5)", true },
        { "Fetch", new GitProgress("Receiving objects", 42) { Done = 254, Total = 606, Transferred = "7.31 MiB", Rate = "14.47 MiB/s" }, "Fetch · Receiving objects 42% (254/606) · 7.3 MiB at 14.5 MiB/s", true },
        { "Fetch", new GitProgress("Resolving deltas", 66) { Done = 2, Total = 3 }, "Fetch · Resolving deltas 66% (2/3)", true },
        { "Push", new GitProgress("Analyzing objects…", null) { Remote = true, RemoteName = "origin" }, "Push · origin: Analyzing objects…", false },
        { "Pull", new GitProgress("Updating your files", 18) { Done = 1081, Total = 6004, ChangesFiles = true }, "Pull · Updating your files 18% (1081/6004)", true },
        { "Push", new GitProgress("Writing objects", 33) { Done = 1, Total = 3, Transferred = "8.61 MiB", Rate = "35.47 MiB/s" }, "Push · Writing objects 33% (1/3) · 8.6 MiB at 35.5 MiB/s", true },
        { "Push", new GitProgress("Resolving deltas", 66) { Remote = true, RemoteName = "origin" }, "Push · origin: Resolving deltas 66%", true }
    };

    [Theory]
    [MemberData(nameof(ProgressRows))]
    public void The_busy_text_names_the_operation_and_its_phase(string operation, GitProgress? progress, string expected, bool hasPercent)
    {
        using var lease = _ui.H.Coordinator.TryBegin(operation)!;
        _ui.State.Progress = progress;

        Assert.Equal(expected, _ui.StatusBar.Progress.Text);
        Assert.Equal(hasPercent, _ui.StatusBar.Progress.HasPercent);
        Assert.Equal(progress?.Percent ?? 0, _ui.StatusBar.Progress.Percent);
    }

    [Fact]
    public void The_tooltip_lists_the_finished_phases_and_the_next_run_starts_empty()
    {
        var progress = _ui.StatusBar.Progress;
        using (_ui.H.Coordinator.TryBegin("Fetch"))
        {
            Assert.Null(progress.Tooltip);
            _ui.State.Progress = new GitProgress("Counting objects", 100) { Remote = true };
            _ui.State.Progress = new GitProgress("Compressing objects", 100) { Remote = true };
            _ui.State.Progress = new GitProgress("Receiving objects", 42);

            Assert.Equal("Counting objects: done · Compressing objects: done · Receiving objects 42%", progress.Tooltip);
        }

        Assert.Equal(string.Empty, progress.Text);
        using var next = _ui.H.Coordinator.TryBegin("Push")!;
        Assert.Null(progress.Tooltip);
    }

    [Fact]
    public void After_a_minute_without_a_report_the_text_says_so_and_a_report_clears_it()
    {
        var progress = _ui.StatusBar.Progress;
        var raised = 0;
        progress.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(OperationProgressViewModel.Text) ? 1 : 0;
        using var lease = _ui.H.Coordinator.TryBegin("Fetch")!;

        _ui.Time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal("Fetch", progress.Text);

        raised = 0;
        _ui.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("Fetch · no response for 1 min", progress.Text);
        Assert.True(raised > 0);

        _ui.State.Progress = new GitProgress("Receiving objects", 42);
        Assert.Equal("Fetch · Receiving objects 42%", progress.Text);

        _ui.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("Fetch · Receiving objects 42% · no response for 2 min", progress.Text);
    }

    [Fact]
    public void Nothing_counts_as_quiet_while_idle()
    {
        _ui.Time.Advance(TimeSpan.FromMinutes(5));
        using var lease = _ui.H.Coordinator.TryBegin("Fetch")!;

        Assert.Equal("Fetch", _ui.StatusBar.Progress.Text);
    }

    [Theory]
    [InlineData("Receiving objects")]
    [InlineData("Checking out files")] // clone's checkout fills a new folder
    public void Cancel_stops_at_once_outside_the_updating_your_files_phase(string phase)
    {
        using var lease = _ui.H.Coordinator.TryBegin("Pull")!;
        _ui.State.Progress = new GitProgress(phase, 42);

        _ui.StatusBar.Progress.CancelCommand.Execute(null);

        Assert.True(lease.Token.IsCancellationRequested);
        Assert.Null(_ui.Overlay.Dialog);
    }

    [Fact]
    public void While_pull_updates_files_cancel_asks_and_keep_going_does_not_cancel()
    {
        using var lease = _ui.H.Coordinator.TryBegin("Pull")!;
        _ui.State.Progress = RemoteHold.UpdatingFiles;

        _ui.StatusBar.Progress.CancelCommand.Execute(null);

        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.Equal("Stop updating your files?", dialog.Title);
        Assert.True(dialog.IsWarning);
        Assert.Equal(["Keep going", "Stop anyway"], dialog.Buttons.Select(button => button.Label));
        Assert.True(dialog.Buttons[1].IsDanger);
        Assert.Contains("It has written 1081 of 6004 files so far.", dialog.Callouts.Single().Text);
        Assert.False(lease.Token.IsCancellationRequested);

        dialog.Buttons[0].Command.Execute(null);

        Assert.False(lease.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task Stop_anyway_cancels_the_pull()
    {
        using var lease = _ui.H.Coordinator.TryBegin("Pull")!;
        _ui.State.Progress = new GitProgress("Updating your files", null) { ChangesFiles = true }; // as the merge starts: no counts yet

        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.DoesNotContain("files so far", dialog.Callouts.Single().Text);
        Assert.Contains("Git will refuse to pull again until you clean up.", dialog.Callouts.Single().Text);

        dialog.Buttons[1].Command.Execute(null);

        await Ui.UntilAsync(() => lease.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task The_question_goes_away_when_the_pull_finishes_on_its_own()
    {
        var lease = _ui.H.Coordinator.TryBegin("Pull")!;
        _ui.State.Progress = RemoteHold.UpdatingFiles;
        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);

        lease.Dispose();

        Assert.True(dialog.IsClosed);
        Assert.Null(await dialog.Result);
        Assert.Null(_ui.H.Coordinator.ActiveOperation);
    }
}
