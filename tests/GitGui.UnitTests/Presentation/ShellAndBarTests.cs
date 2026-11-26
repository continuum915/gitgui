using GitGui.App.ViewModels;
using GitGui.Application.Operations;
using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class ShellAndBarTests
{
    private readonly Ui _ui = new();

    [Fact]
    public async Task Open_applies_the_resolved_root_branch_and_recents()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(), @"C:\repos\a\sub");
        _ui.Bar.PendingPath = @"C:\repos\a\sub";

        await _ui.Bar.OpenCommand.ExecuteAsync(null);

        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot);
        Assert.Equal(Harness.RepoA, _ui.Bar.PendingPath);
        Assert.Equal("main", _ui.Bar.Branch);
        Assert.Equal([Harness.RepoA], _ui.Bar.Recents);
    }

    [Fact]
    public async Task A_failed_open_names_the_input_and_keeps_the_active_repository_labelled()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.Bar.PendingPath = @"C:\typo\path";

        await _ui.Bar.OpenCommand.ExecuteAsync(null);

        Assert.Equal(@"C:\typo\path", _ui.Bar.PendingPath);
        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot);
        Assert.Contains(@"C:\typo\path", _ui.State.Message);
        Assert.Contains($"Still showing {Harness.RepoA}", _ui.State.Message);
        Assert.True(_ui.State.IsError);
        Assert.Single(_ui.Changes.Working);
    }

    [Fact]
    public async Task Typing_a_different_path_does_not_change_what_refresh_targets()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status());
        _ui.Bar.PendingPath = Harness.RepoB;

        await _ui.Bar.RefreshCommand.ExecuteAsync(null);

        Assert.All(_ui.H.Git.StatusCalls, call => Assert.Equal(Harness.RepoA, call.Root));
    }

    [Fact]
    public async Task Opening_and_refreshing_are_unavailable_while_an_operation_runs()
    {
        await _ui.H.OpenAAsync();

        using (_ui.H.Coordinator.TryBegin("other"))
        {
            Assert.False(_ui.Bar.OpenCommand.CanExecute(null));
            Assert.False(_ui.Bar.RefreshCommand.CanExecute(null));
            Assert.True(_ui.State.IsBusy);
        }

        Assert.True(_ui.Bar.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public void Refresh_is_unavailable_before_a_repository_is_open()
    {
        Assert.False(_ui.Bar.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public async Task Selecting_a_recent_repository_goes_through_the_same_validated_open()
    {
        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status());

        await _ui.Bar.OpenRecentCommand.ExecuteAsync(Harness.RepoB);
        await _ui.Bar.OpenRecentCommand.ExecuteAsync(@"C:\gone");

        Assert.Equal(Harness.RepoB, _ui.Bar.ActiveRoot);
        Assert.Contains(@"C:\gone", _ui.State.Message);
    }

    [Fact]
    public async Task Start_reopens_the_saved_repository_and_survives_unreadable_preferences()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(Harness.Modified("a.txt")));
        _ui.H.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]);

        await _ui.Bar.StartCommand.ExecuteAsync(null);

        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot);
        Assert.Equal(Harness.RepoA, _ui.Bar.PendingPath);

        var broken = new Ui();
        broken.H.Git.LoadFailure = new IOException("corrupt");
        await broken.Bar.StartCommand.ExecuteAsync(null);

        Assert.Contains("corrupt", broken.State.Warning);
        broken.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        broken.Bar.PendingPath = Harness.RepoA;
        await broken.Bar.OpenCommand.ExecuteAsync(null);
        Assert.Equal(Harness.RepoA, broken.Bar.ActiveRoot);
    }

    [Fact]
    public async Task A_preferences_save_warning_is_shown_beside_the_successful_result()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(Harness.Modified("a.txt")));
        _ui.H.Git.SaveFailure = new IOException("read-only disk");
        _ui.Bar.PendingPath = Harness.RepoA;

        await _ui.Bar.OpenCommand.ExecuteAsync(null);

        Assert.Single(_ui.Changes.Working);
        Assert.Contains("read-only disk", _ui.State.Warning);
        Assert.False(_ui.State.IsError);
    }

    [Fact]
    public async Task The_branch_note_reflects_stale_status_and_in_progress_operations()
    {
        await _ui.H.OpenAAsync();
        Assert.Equal(string.Empty, _ui.Bar.Note);

        _ui.H.Sessions.MarkStale();
        Assert.Contains("outdated", _ui.Bar.Note);

        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status() with { InProgressOperation = GitGui.Domain.Git.GitOperationKind.Rebase };
        await _ui.H.Sessions.RefreshAsync();
        Assert.Contains("A rebase is in progress", _ui.Bar.Note);
    }

    [Fact]
    public async Task Selecting_a_file_in_the_shell_loads_its_diff()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));

        _ui.Changes.SelectedWorking = _ui.Changes.Working.Single();
        await Ui.UntilAsync(() => _ui.Shell.Workspace.Diff.Lines.Count > 0);

        Assert.Equal("a.txt  -  working tree (index to disk)", _ui.Shell.Workspace.Diff.Title);
    }

    [Fact]
    public async Task Disposing_the_shell_cancels_owned_work_refuses_new_work_and_silences_every_child()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        var gate = new TaskCompletionSource();
        _ui.H.Git.StatusHook = (_, _) => gate.Task;
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("late.txt"));
        var raised = 0;
        _ui.Changes.PropertyChanged += (_, _) => raised++;
        _ui.Bar.PropertyChanged += (_, _) => raised++;
        _ui.State.PropertyChanged += (_, _) => raised++;

        var refresh = _ui.Bar.RefreshCommand.ExecuteAsync(null);
        raised = 0; // starting the refresh legitimately flipped the busy flag; only count what happens after closing
        _ui.Shell.Dispose();
        gate.SetResult();
        await refresh;

        Assert.Equal(0, raised);
        Assert.Single(_ui.Changes.Working);
        Assert.Equal("a.txt", _ui.Changes.Working[0].Path);
        Assert.Null(_ui.H.Coordinator.TryBegin("after close"));
    }

    [Fact]
    public void Cancel_is_available_only_while_busy_and_cancels_the_running_operation()
    {
        Assert.False(_ui.StatusBar.Progress.CancelCommand.CanExecute(null));

        using var lease = _ui.H.Coordinator.TryBegin("work")!;
        Assert.True(_ui.StatusBar.Progress.CancelCommand.CanExecute(null));

        _ui.StatusBar.Progress.CancelCommand.Execute(null);

        Assert.True(lease.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task Regaining_focus_shows_an_edit_made_in_another_tool_without_a_message()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.State.Show(OperationOutcome.Succeeded("Earlier", "Committed abc1234."));
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt"), Harness.Modified("b.txt"));

        await _ui.Bar.FocusRefreshCommand.ExecuteAsync(null);

        Assert.Equal(2, _ui.Changes.Working.Count);
        Assert.Equal("Committed abc1234.", _ui.State.Message);
    }

    [Fact]
    public async Task Focus_refresh_does_nothing_without_a_repository_or_while_busy()
    {
        Assert.False(_ui.Bar.FocusRefreshCommand.CanExecute(null));

        await _ui.H.OpenAAsync();
        var calls = _ui.H.Git.StatusCalls.Count;
        using (_ui.H.Coordinator.TryBegin("other"))
        {
            Assert.False(_ui.Bar.FocusRefreshCommand.CanExecute(null));
        }

        Assert.Equal(calls, _ui.H.Git.StatusCalls.Count);
    }

    [Fact]
    public async Task A_failed_focus_refresh_is_reported_and_marks_status_outdated()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.StatusFailure = new InvalidOperationException("repository vanished");

        await _ui.Bar.FocusRefreshCommand.ExecuteAsync(null);

        Assert.True(_ui.State.IsError);
        Assert.Contains("repository vanished", _ui.State.Message);
    }
}
