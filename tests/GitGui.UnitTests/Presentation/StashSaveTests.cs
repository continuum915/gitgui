using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The toolbar Stash button, its dialog and the palette row.</summary>
public sealed class StashSaveTests
{
    private readonly Ui _ui = new();

    private StashActionsViewModel Actions => _ui.StashActions;

    private static GitFileStatus Untracked(string path) => Harness.File(path, GitFileState.Untracked, GitFileState.Untracked);

    private async Task OpenAsync(params GitFileStatus[] files)
    {
        await _ui.H.OpenAAsync(files);
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(files);
        _ui.H.Stash.Pushed = () => _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status();
    }

    // Starts the save; it waits on the dialog, so it is not awaited here.
    private (DialogViewModel Dialog, StashSaveForm Form) Ask()
    {
        _ = Actions.SaveCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        return (dialog, Assert.IsType<StashSaveForm>(dialog.Body));
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    [Fact]
    public async Task The_button_says_why_it_is_unavailable()
    {
        Assert.Equal("Open a repository first.", Actions.SaveHint);
        Assert.False(Actions.SaveCommand.CanExecute(null));

        await OpenAsync();
        Assert.Equal("There is nothing to stash.", Actions.SaveHint);
        Assert.Equal(Actions.SaveHint, Actions.SaveTooltip);

        var conflicted = Harness.Status(Harness.File("a.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true));
        _ui.H.Git.Statuses[Harness.RepoA] = conflicted;
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => Actions.SaveHint?.StartsWith("Resolve the conflicts", StringComparison.Ordinal) == true);

        var unborn = Harness.Status(Harness.Modified("a.txt"));
        _ui.H.Git.Statuses[Harness.RepoA] = unborn with { Branch = unborn.Branch with { IsUnborn = true } };
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => Actions.SaveHint?.Contains("no commits yet", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Untracked_files_alone_are_something_to_stash()
    {
        await OpenAsync(Untracked("new.txt"));

        Assert.Null(Actions.SaveHint);
        Assert.True(Actions.SaveCommand.CanExecute(null));
        Assert.StartsWith("Put your changes away", Actions.SaveTooltip);
    }

    [Fact]
    public async Task The_dialog_offers_a_message_and_untracked_files_on_by_default_and_shows_the_command()
    {
        await OpenAsync(Harness.Modified("a.txt"), Untracked("new.txt"));

        var (dialog, form) = Ask();

        Assert.Equal("Stash changes", dialog.Title);
        Assert.Equal("WIP on main", form.Placeholder);
        Assert.True(form.IncludeUntracked);
        Assert.Equal("1 untracked file. Left out, it stays in the working tree.", form.UntrackedNote);
        Assert.Equal("git stash push --include-untracked", dialog.Command);

        form.Message = "  half-done \"audit\"  ";
        form.IncludeUntracked = false;
        Assert.Equal("git stash push -m \"half-done \\\"audit\\\"\"", dialog.Command);
        Assert.Empty(_ui.H.Stash.PushCalls);
    }

    [Fact]
    public async Task Cancel_stashes_nothing()
    {
        await OpenAsync(Harness.Modified("a.txt"));

        Choose(Ask().Dialog, "cancel");
        await Task.Delay(20);

        Assert.Empty(_ui.H.Stash.PushCalls);
    }

    [Fact]
    public async Task Stash_saves_the_message_and_option_toasts_and_reloads_the_list()
    {
        await OpenAsync(Harness.Modified("a.txt"), Harness.StagedModified("b.txt"), Untracked("new.txt"));
        await Ui.UntilAsync(() => _ui.Stashes.HasNote);

        var (dialog, form) = Ask();
        form.Message = " audit log ";
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Stashes.Count == 1);

        Assert.Equal(("audit log", true), Assert.Single(_ui.H.Stash.PushCalls));
        Assert.Equal("Stashed 3 files · the working tree is clean", _ui.Overlay.Toast?.Message);
        Assert.Equal("audit log", _ui.Stashes.Rows[0].Message);
        await Ui.UntilAsync(() => _ui.Changes.Working.Count == 0);
    }

    [Fact]
    public async Task Enter_in_the_message_box_stashes_and_a_blank_message_keeps_gits_own()
    {
        await OpenAsync(Harness.Modified("a.txt"), Untracked("new.txt"));

        var (_, form) = Ask();
        form.IncludeUntracked = false;
        form.SubmitCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.Equal((null, false), Assert.Single(_ui.H.Stash.PushCalls));
        Assert.Equal("Stashed 1 file · 1 untracked file was left in place", _ui.Overlay.Toast!.Message);
    }

    [Fact]
    public async Task A_git_refusal_is_a_warning_and_the_list_is_read_again()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        await Ui.UntilAsync(() => _ui.Stashes.HasNote);
        var reads = _ui.H.Stash.ListCalls;
        _ui.H.Stash.WriteFailure = new GitCommandException("There was nothing to stash, so nothing was changed.", new GitCommandResult(0, "", ""), isRefusal: true);

        Choose(Ask().Dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.True(_ui.Overlay.Toast!.IsWarning);
        await Ui.UntilAsync(() => _ui.H.Stash.ListCalls > reads);
    }

    [Fact]
    public async Task The_palette_row_runs_the_same_command_and_carries_its_reason()
    {
        var item = PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace).Single(item => item.Label == "Stash changes…");

        Assert.Same(Actions.SaveCommand, item.Command);
        Assert.Equal("Open a repository first.", item.Reason!());
        Assert.Contains("shelve", item.Aliases);
    }
}
