using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>"Remove lock file…" on a lock failure's toast, and its warning.</summary>
public sealed class LockFileDialogTests
{
    private const string RefLock = "C:/repos/a/.git/refs/remotes/origin/main.lock";

    private readonly Ui _ui = new();

    private static GitCommandException LockFailure(string operation) =>
        new($"{operation} failed: Git found a lock file (.git/refs/remotes/origin/main.lock). Another Git program may be running, or it was left behind.",
            new GitCommandResult(1, "", $"error: Unable to create '{RefLock}': File exists.")) { LockPath = RefLock };

    private async Task<ToastAction> FailFetchOnLockAsync()
    {
        await _ui.H.OpenAAsync();
        _ui.H.LockFileDisk.Files[RefLock] = _ui.H.Time.GetUtcNow() - TimeSpan.FromMinutes(12);
        _ui.H.Git.FetchFailure = LockFailure("Fetch");
        await _ui.Remote.FetchCommand.ExecuteAsync(null);
        Assert.True(_ui.Overlay.Toast!.IsError);
        return _ui.Overlay.Toast.Action!;
    }

    private async Task<DialogViewModel> OpenDialogAsync(ToastAction action)
    {
        action.Command.Execute(action.Parameter);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        return _ui.Overlay.Dialog!;
    }

    [Fact]
    public async Task A_fetch_refused_by_a_lock_file_offers_to_remove_it()
    {
        var action = await FailFetchOnLockAsync();

        Assert.Equal("Remove lock file…", action.Label);
        Assert.Same(_ui.Remote.LockFile.RemoveCommand, action.Command);
        Assert.Equal(RefLock, action.Parameter);
    }

    [Fact]
    public async Task A_pull_or_push_refused_by_a_lock_file_offers_it_too()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, new GitRepositoryStatus(new("main", "origin/main", 1, 1), [], false));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.H.Git.PullFailure = LockFailure("Pull");
        await _ui.Remote.PullCommand.ExecuteAsync(null);
        Assert.Equal("Remove lock file…", _ui.Overlay.Toast!.Action?.Label);

        _ui.H.Git.PushFailure = LockFailure("Push");
        await _ui.Remote.PushCommand.ExecuteAsync(null);
        Assert.Equal("Remove lock file…", _ui.Overlay.Toast!.Action?.Label);
        Assert.NotNull(_ui.Remote.ForcePush.LockFileOffer);
    }

    [Fact]
    public async Task The_warning_names_the_file_and_its_age_with_remove_as_the_danger_button()
    {
        var dialog = await OpenDialogAsync(await FailFetchOnLockAsync());

        Assert.Equal("Remove lock file", dialog.Title);
        Assert.True(dialog.IsWarning);
        Assert.Equal(".git/refs/remotes/origin/main.lock · 12 minutes old", dialog.Subtitle);
        Assert.Contains("This one is 12 minutes old.", Assert.Single(dialog.Callouts).Text);
        Assert.Equal(["Cancel", "Remove"], dialog.Buttons.Select(button => button.Label));
        Assert.True(dialog.Buttons[1].IsDanger);
    }

    [Fact]
    public async Task Remove_deletes_the_file_and_reports_it()
    {
        var dialog = await OpenDialogAsync(await FailFetchOnLockAsync());

        dialog.Buttons.Single(button => button.Label == "Remove").Command.Execute(null);
        await Ui.UntilAsync(() => _ui.H.LockFileDisk.Deleted.Count == 1 && _ui.State.Message!.StartsWith("Removed"));

        Assert.Equal([RefLock], _ui.H.LockFileDisk.Deleted);
        Assert.Equal("Removed .git/refs/remotes/origin/main.lock. You can try again now.", _ui.State.Message);
        Assert.False(_ui.State.IsError);
    }

    [Fact]
    public async Task Cancel_removes_nothing()
    {
        var dialog = await OpenDialogAsync(await FailFetchOnLockAsync());

        dialog.Buttons.Single(button => button.Label == "Cancel").Command.Execute(null);
        await Task.Delay(50);

        Assert.Empty(_ui.H.LockFileDisk.Deleted);
        Assert.Null(_ui.Overlay.Dialog);
    }

    [Fact]
    public async Task The_action_is_unavailable_while_the_app_runs_an_operation()
    {
        var action = await FailFetchOnLockAsync();

        using (_ui.H.Coordinator.TryBegin("Fetch"))
        {
            Assert.False(action.Command.CanExecute(action.Parameter));
        }

        Assert.True(action.Command.CanExecute(action.Parameter));
    }

    [Fact]
    public async Task A_lock_file_that_is_already_gone_gets_a_warning_instead_of_the_dialog()
    {
        var action = await FailFetchOnLockAsync();
        _ui.H.LockFileDisk.Files.Clear();

        await _ui.Remote.LockFile.RemoveCommand.ExecuteAsync(action.Parameter);

        Assert.Null(_ui.Overlay.Dialog);
        Assert.True(_ui.State.IsWarning);
        Assert.StartsWith(".git/refs/remotes/origin/main.lock is no longer there", _ui.State.Message);
    }
}
