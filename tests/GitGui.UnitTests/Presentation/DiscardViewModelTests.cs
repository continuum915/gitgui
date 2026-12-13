using GitGui.App.ViewModels;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class DiscardViewModelTests
{
    private readonly Ui _ui = new();

    private async Task OpenWithModifiedAsync()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt"));
    }

    // Starts the request; it waits on the dialog, so it is not awaited here.
    private DialogViewModel Ask()
    {
        _ = _ui.Discard.RequestCommand.ExecuteAsync(_ui.Changes.Working[0]);
        return Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    [Fact]
    public async Task Asking_to_discard_shows_a_danger_dialog_with_the_backup_and_command_and_changes_nothing()
    {
        await OpenWithModifiedAsync();

        var dialog = Ask();

        Assert.True(dialog.IsDanger);
        Assert.Equal("Discard changes to a.txt?", dialog.Title);
        Assert.Contains(dialog.Callouts, callout => callout.Text.Contains("backup stash", StringComparison.Ordinal));
        Assert.Contains("git restore -- a.txt", dialog.Command);
        Assert.Empty(_ui.H.Git.DiscardCalls);
    }

    [Fact]
    public async Task Cancel_or_dismiss_discards_nothing()
    {
        await OpenWithModifiedAsync();

        Choose(Ask(), "cancel");
        await Ui.UntilAsync(() => _ui.Discard.RequestCommand.CanExecute(_ui.Changes.Working[0]));
        Ask();
        _ui.Overlay.DismissCommand.Execute(null);
        await Task.Delay(20);

        Assert.Empty(_ui.H.Git.DiscardCalls);
    }

    [Fact]
    public async Task Confirming_discards_that_file_and_toasts_the_backup()
    {
        await OpenWithModifiedAsync();

        Choose(Ask(), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.State.Message is not null && _ui.State.Message.StartsWith("Discarded", StringComparison.Ordinal));

        var call = Assert.Single(_ui.H.Git.DiscardCalls);
        Assert.Equal(Harness.RepoA, call.Root);
        Assert.Equal(["a.txt"], call.Paths);
        Assert.Equal("Discarded unstaged changes to a.txt. To get them back: git stash apply abc1234def", _ui.State.Message);
    }

    [Fact]
    public async Task Files_that_change_while_the_dialog_is_open_are_never_discarded()
    {
        await OpenWithModifiedAsync();
        var dialog = Ask();
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt"), Harness.Modified("b.txt"));
        await _ui.Bar.RefreshCommand.ExecuteAsync(null);

        Choose(dialog, DialogViewModel.Confirmed);
        // The earlier "Opened" message is already showing, so wait for the refusal itself.
        await Ui.UntilAsync(() => _ui.State.Message?.Contains("changes were updated after you reviewed them", StringComparison.Ordinal) == true);

        Assert.Empty(_ui.H.Git.DiscardCalls);
    }

    [Fact]
    public async Task A_failed_backup_is_reported_and_nothing_is_claimed_discarded()
    {
        await OpenWithModifiedAsync();
        _ui.H.Git.DiscardFailure = new InvalidOperationException("Nothing was discarded because a backup could not be made.");

        Choose(Ask(), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.State.IsError);

        Assert.True(_ui.State.IsError);
        Assert.Contains("Nothing was discarded", _ui.State.Message);
    }

    [Fact]
    public async Task Untracked_and_staged_only_rows_offer_no_discard()
    {
        await _ui.H.OpenAAsync(Harness.File("new.txt", GitFileState.Unmodified, GitFileState.Untracked), Harness.StagedModified("s.txt"));

        Assert.All(_ui.Changes.Working, row => Assert.False(row.CanDiscard));
        Assert.All(_ui.Changes.Staged, row => Assert.False(row.CanDiscard));
    }

    [Fact]
    public async Task Discard_is_unavailable_while_busy_or_when_status_is_outdated()
    {
        await OpenWithModifiedAsync();

        using (_ui.H.Coordinator.TryBegin("other"))
        {
            Assert.False(_ui.Discard.RequestCommand.CanExecute(_ui.Changes.Working[0]));
        }

        _ui.H.Sessions.MarkStale();
        Assert.False(_ui.Discard.RequestCommand.CanExecute(_ui.Changes.Working[0]));
    }

    [Fact]
    public async Task The_workflow_refuses_a_file_that_is_no_longer_discardable()
    {
        await OpenWithModifiedAsync();
        var snapshot = _ui.H.Sessions.Current!;
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt"));

        var outcome = await _ui.H.Discards.DiscardAsync(new GitGui.Application.Changes.DiscardRequest(snapshot.Session.Id, snapshot.Revision, "gone.txt"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Empty(_ui.H.Git.DiscardCalls);
    }

    private void Select(params string[] paths)
    {
        var rows = paths.Select(path => (object)_ui.Changes.WorkingList.Files.Single(entry => entry.Path == path)).ToArray();
        _ui.Changes.Selection.WorkingRow = rows[0];
        _ui.Changes.Selection.Report(ChangeSection.Working, rows);
    }

    private async Task OpenWithAsync(params GitFileStatus[] files)
    {
        await _ui.H.OpenAAsync(files);
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(files);
        await Ui.UntilAsync(() => _ui.Changes.WorkingList.Files.Count() == files.Length);
    }

    [Fact]
    public async Task Discarding_a_multi_selection_asks_once_lists_the_files_and_discards_them_together()
    {
        await OpenWithAsync(Harness.Modified("a.txt"), Harness.Modified("src/b.cs"), Harness.Modified("c.md"));
        Select("a.txt", "src/b.cs");

        Assert.Equal("Discard changes to 2 files…", _ui.Discard.SelectedLabel);
        _ = _ui.Discard.DiscardSelectedCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.Equal("Discard changes to 2 files?", dialog.Title);
        Assert.Contains("src/b.cs", dialog.Subtitle);
        Assert.Contains("git restore -- a.txt src/b.cs", dialog.Command);
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Git.DiscardCalls.Count == 1 && _ui.State.Message is not null);

        Assert.Equal(["a.txt", "src/b.cs"], _ui.H.Git.DiscardCalls[0].Paths);
        Assert.Equal("Discarded unstaged changes to 2 files. To get them back: git stash apply abc1234def", _ui.State.Message);
    }

    [Fact]
    public async Task One_selected_file_reads_as_a_plain_discard()
    {
        await OpenWithAsync(Harness.Modified("a.txt"), Harness.Modified("c.md"));
        Select("c.md");

        Assert.Equal("Discard changes…", _ui.Discard.SelectedLabel);
        _ = _ui.Discard.DiscardSelectedCommand.ExecuteAsync(null);

        Assert.Equal("Discard changes to c.md?", Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog).Title);
    }

    [Fact]
    public async Task An_untracked_file_in_the_selection_turns_discard_off_with_the_reason()
    {
        await OpenWithAsync(Harness.Modified("a.txt"), Harness.File("new.txt", GitFileState.Untracked, GitFileState.Untracked));
        Select("a.txt", "new.txt");

        Assert.False(_ui.Discard.DiscardSelectedCommand.CanExecute(null));
        Assert.StartsWith("Untracked files have no earlier version", _ui.Discard.SelectedTooltip, StringComparison.Ordinal);

        Select("a.txt");
        await Ui.UntilAsync(() => _ui.Discard.DiscardSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_workflow_refuses_the_whole_request_when_one_file_changed_since()
    {
        await OpenWithAsync(Harness.Modified("a.txt"));
        var snapshot = _ui.H.Sessions.Current!;

        var outcome = await _ui.H.Discards.DiscardAsync(new GitGui.Application.Changes.DiscardRequest(snapshot.Session.Id, snapshot.Revision, ["a.txt", "gone.txt"]));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Empty(_ui.H.Git.DiscardCalls);
    }
}
