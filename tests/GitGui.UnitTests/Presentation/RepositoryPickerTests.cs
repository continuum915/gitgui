using GitGui.App.ViewModels;
using GitGui.Application.Sessions;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The toolbar repository picker, the "Open repository" dialog, and the window's empty states.</summary>
public sealed class RepositoryPickerTests
{
    private readonly Ui _ui = new();

    private FakeGit Git => _ui.H.Git;

    private async Task StartWithAAsync(params string[] recents)
    {
        Git.AddRepository(Harness.RepoA, Harness.Status());
        Git.AddRepository(Harness.RepoB, Harness.Status(), @"C:\repos\b\sub");
        Git.State = new AppState(Harness.RepoA, recents);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
    }

    // The command runs until its dialog's result has been handled, so wait for the previous one to finish.
    private async Task<(DialogViewModel Dialog, OpenRepositoryForm Form)> ShowOpenDialogAsync()
    {
        await Ui.UntilAsync(() => _ui.Picker.ShowOpenDialogCommand.CanExecute(null));
        _ui.Picker.ShowOpenDialogCommand.Execute(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        return (dialog, Assert.IsType<OpenRepositoryForm>(dialog.Body));
    }

    [Fact]
    public async Task Recent_repositories_leave_out_the_open_one_and_show_folder_names()
    {
        await StartWithAAsync(Harness.RepoA, Harness.RepoB, @"C:\repos\gone\");

        Assert.Equal([Harness.RepoB, @"C:\repos\gone\"], _ui.Picker.Lists.Recents.Select(row => row.Path));
        Assert.Equal(["b", "gone"], _ui.Picker.Lists.Recents.Select(row => row.Name));
        Assert.True(_ui.Picker.Lists.HasRecents);
        Assert.Equal("Add worktree to a…", _ui.Picker.AddWorktreeLabel);
    }

    [Fact]
    public async Task Choosing_a_recent_repository_closes_the_picker_and_opens_it()
    {
        await StartWithAAsync(Harness.RepoA, Harness.RepoB);
        _ui.Picker.ToggleCommand.Execute(null);

        _ui.Picker.OpenRecentCommand.Execute(_ui.Picker.Lists.Recents[0]);
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);

        Assert.False(_ui.Picker.IsOpen);
        Assert.Equal([Harness.RepoA], _ui.Picker.Lists.Recents.Select(row => row.Path));
    }

    [Fact]
    public async Task The_open_dialog_starts_from_the_open_path_and_opens_what_was_typed()
    {
        await StartWithAAsync();
        _ui.Picker.IsOpen = true;

        var (dialog, form) = await ShowOpenDialogAsync();
        Assert.False(_ui.Picker.IsOpen);
        Assert.Equal("Open repository", dialog.Title);
        Assert.Equal(Harness.RepoA, form.Path);

        form.Path = @"  C:\repos\b\sub ";
        form.SubmitCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Picker.ShowOpenDialogCommand.CanExecute(null));

        Assert.False(_ui.Overlay.IsOpen);
        Assert.Equal(Harness.RepoB, _ui.Bar.ActiveRoot);
        Assert.Equal(Harness.RepoB, _ui.Bar.PendingPath); // the validated root replaces the typed subfolder
    }

    [Fact]
    public async Task A_failed_open_shows_an_error_and_keeps_the_open_repository()
    {
        await StartWithAAsync();
        var (dialog, form) = await ShowOpenDialogAsync();
        // Background loads from the first open may post their own toasts later, so record every toast shown.
        var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
        _ui.Overlay.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OverlayViewModel.Toast) && _ui.Overlay.Toast is { IsError: true } toast)
            {
                errors.Enqueue(toast.Message);
            }
        };

        form.Path = @"C:\not-a-repo";
        dialog.Buttons.Single(button => button.Result == RepositoryPickerViewModel.OpenResult).Command.Execute(null);
        await Ui.UntilAsync(() => !errors.IsEmpty);

        Assert.Contains(@"C:\not-a-repo", Assert.Single(errors));
        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot);
    }

    [Fact]
    public async Task Cancelling_or_dismissing_the_dialog_opens_nothing()
    {
        await StartWithAAsync();
        var opens = Git.SavedStates.Count;

        var (dialog, form) = await ShowOpenDialogAsync();
        form.Path = Harness.RepoB;
        dialog.Buttons.Single(button => button.Label == "Cancel").Command.Execute(null);
        (_, form) = await ShowOpenDialogAsync();
        form.Path = Harness.RepoB;
        _ui.Overlay.DismissCommand.Execute(null);
        await Task.Delay(20);

        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot);
        Assert.Equal(opens, Git.SavedStates.Count);
    }

    [Fact]
    public async Task Browsing_opens_the_chosen_folder_and_a_cancelled_or_broken_picker_opens_nothing()
    {
        await StartWithAAsync();

        var (_, form) = await ShowOpenDialogAsync();
        await form.BrowseCommand.ExecuteAsync(new Func<Task<string?>>(() => Task.FromResult<string?>(null)));
        Assert.True(_ui.Overlay.IsOpen);

        await form.BrowseCommand.ExecuteAsync(new Func<Task<string?>>(() => throw new InvalidOperationException("picker broke")));
        Assert.True(_ui.State.IsError);
        Assert.Contains("picker broke", _ui.State.Message + _ui.State.Details);

        await form.BrowseCommand.ExecuteAsync(new Func<Task<string?>>(() => Task.FromResult<string?>(@"C:\repos\b\sub")));
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);
        Assert.False(_ui.Overlay.IsOpen);
    }

    // The folder picker closing re-activates the window, which starts a focus refresh just as the dialog asks to open.
    [Fact]
    public async Task A_folder_chosen_while_a_focus_refresh_runs_opens_once_the_refresh_ends()
    {
        await StartWithAAsync();
        var (_, form) = await ShowOpenDialogAsync();
        var refresh = _ui.H.Coordinator.TryBegin("Refresh status");
        Assert.NotNull(refresh);

        await form.BrowseCommand.ExecuteAsync(new Func<Task<string?>>(() => Task.FromResult<string?>(@"C:\repos\b\sub")));
        Assert.False(_ui.Overlay.IsOpen);
        await Task.Delay(50); // let the dialog's result reach the open while the refresh still holds the slot
        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot); // nothing runs alongside the refresh

        refresh.Dispose();
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);
    }

    [Fact]
    public void Only_one_picker_is_open_at_a_time()
    {
        _ui.Picker.ToggleCommand.Execute(null);
        Assert.True(_ui.Picker.IsOpen);

        _ui.Branches.IsOpen = true;
        Assert.False(_ui.Picker.IsOpen);

        _ui.Picker.IsOpen = true;
        Assert.False(_ui.Branches.IsOpen);

        _ui.Picker.ToggleCommand.Execute(null);
        Assert.False(_ui.Picker.IsOpen);
    }

    [Fact]
    public async Task Escape_closes_the_dialog_then_an_open_picker_then_the_toast()
    {
        await StartWithAAsync();
        Assert.True(_ui.Overlay.HasToast);
        _ui.Picker.IsOpen = true;
        await ShowOpenDialogAsync();
        _ui.Picker.IsOpen = true; // the view closes pickers when a dialog opens; here one stays open behind it

        _ui.Shell.Shortcuts.Escape.Execute(null);
        Assert.False(_ui.Overlay.IsOpen);
        Assert.True(_ui.Picker.IsOpen);

        _ui.Shell.Shortcuts.Escape.Execute(null);
        Assert.False(_ui.Picker.IsOpen);
        Assert.True(_ui.Overlay.HasToast);

        _ui.Shell.Shortcuts.Escape.Execute(null);
        Assert.False(_ui.Overlay.HasToast);
    }

    [Fact]
    public async Task The_welcome_state_shows_only_after_startup_finds_nothing_to_open()
    {
        Assert.False(_ui.Bar.ShowsWelcome);

        await _ui.Bar.StartCommand.ExecuteAsync(null);

        Assert.True(_ui.Bar.ShowsWelcome);
        Assert.False(_ui.Bar.IsGitMissing);
        Assert.Null(_ui.Bar.GitMessage);

        Git.AddRepository(Harness.RepoA, Harness.Status());
        await _ui.Bar.OpenRecentCommand.ExecuteAsync(Harness.RepoA);
        Assert.False(_ui.Bar.ShowsWelcome);
        Assert.True(_ui.Bar.HasRepository);
    }

    [Fact]
    public async Task Missing_git_shows_its_own_state_and_check_again_reopens_the_last_repository()
    {
        Git.AddRepository(Harness.RepoA, Harness.Status());
        Git.State = new AppState(Harness.RepoA, [Harness.RepoA]);
        Git.ResolveFailure = new InvalidOperationException("Git could not be resolved.");

        await _ui.Bar.StartCommand.ExecuteAsync(null);

        Assert.True(_ui.Bar.IsGitMissing);
        Assert.False(_ui.Bar.ShowsWelcome);
        Assert.Contains("Git was not found", _ui.Bar.GitMessage);
        Assert.Equal("Git could not be resolved.", _ui.Bar.GitDetails);
        Assert.Empty(Git.StatusCalls);

        Git.ResolveFailure = null;
        await _ui.Bar.CheckGitAgainCommand.ExecuteAsync(null);

        Assert.False(_ui.Bar.IsGitMissing);
        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot);
    }

    [Fact]
    public async Task Old_git_warns_but_still_opens()
    {
        Git.Executable = new GitExecutableInfo("old-git", "2.20.1", GitExecutableSourceKind.SystemDiscovered);

        await _ui.Bar.StartCommand.ExecuteAsync(null);

        Assert.False(_ui.Bar.IsGitMissing);
        Assert.True(_ui.Bar.ShowsWelcome);
        Assert.Contains("older than", _ui.Bar.GitMessage);

        Git.AddRepository(Harness.RepoA, Harness.Status());
        await _ui.Bar.OpenRecentCommand.ExecuteAsync(Harness.RepoA);
        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot);
    }

    [Fact]
    public async Task The_session_reuses_a_found_git_and_looks_again_while_it_is_missing()
    {
        Git.ResolveFailure = new InvalidOperationException("none");
        Assert.True((await _ui.H.Sessions.CheckGitAsync()).IsMissing);
        Assert.True((await _ui.H.Sessions.CheckGitAsync()).IsMissing);
        Assert.Equal(2, Git.ResolveCalls);

        Git.ResolveFailure = null;
        Assert.Equal(GitAvailabilityKind.Ready, (await _ui.H.Sessions.CheckGitAsync()).Kind);
        await _ui.H.Sessions.CheckGitAsync();
        Assert.Equal(3, Git.ResolveCalls);
    }

}
