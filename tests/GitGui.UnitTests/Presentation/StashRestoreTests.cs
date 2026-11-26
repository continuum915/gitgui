using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Restore (pop, apply and keep) and drop, from the rows and the palette.</summary>
public sealed class StashRestoreTests
{
    private readonly Ui _ui = new();

    private StashActionsViewModel Actions => _ui.StashActions;

    private async Task<GitStash> OpenWithStashesAsync(params string[] messages)
    {
        _ui.H.Stash.Add(messages.Select(message => FakeStash.Make(message)).ToArray());
        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => _ui.Stashes.Count == messages.Length);
        return _ui.Stashes.Rows[0].Stash;
    }

    // Starts the drop; it waits on the dialog, so it is not awaited here.
    private DialogViewModel AskToDrop(GitStash stash)
    {
        _ = Actions.DropCommand.ExecuteAsync(stash);
        return Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    [Fact]
    public async Task Apply_restores_and_removes_the_stash_and_the_list_follows()
    {
        var stash = await OpenWithStashesAsync("older", "audit log");

        await Actions.PopCommand.ExecuteAsync(stash);
        await Ui.UntilAsync(() => _ui.Stashes.Count == 1);

        Assert.Equal((0, true), Assert.Single(_ui.H.Stash.ApplyCalls));
        Assert.Equal("Restored 'audit log' · the stash was removed", _ui.Overlay.Toast?.Message);
        Assert.Equal("older", _ui.Stashes.Rows[0].Message);
    }

    [Fact]
    public async Task Apply_and_keep_leaves_the_stash_listed()
    {
        var stash = await OpenWithStashesAsync("audit log");

        await Actions.ApplyCommand.ExecuteAsync(stash);

        Assert.Equal((0, false), Assert.Single(_ui.H.Stash.ApplyCalls));
        Assert.Equal("Restored 'audit log' · the stash was kept", _ui.Overlay.Toast?.Message);
        Assert.Equal(1, _ui.Stashes.Count);
    }

    [Fact]
    public async Task Conflicts_warn_and_keep_the_stash()
    {
        var stash = await OpenWithStashesAsync("audit log");
        _ui.H.Stash.ApplyResult = GitStashApplyResult.Conflicts;

        await Actions.PopCommand.ExecuteAsync(stash);

        Assert.True(_ui.Overlay.Toast!.IsWarning);
        Assert.StartsWith("Restored 'audit log' with conflicts", _ui.Overlay.Toast.Message);
        Assert.Equal(1, _ui.Stashes.Count);
    }

    [Fact]
    public async Task A_git_refusal_is_a_warning_with_details()
    {
        var stash = await OpenWithStashesAsync("audit log");
        _ui.H.Stash.WriteFailure = new GitCommandException(
            "Restoring was refused: your local changes would be overwritten. Nothing was changed.",
            new GitCommandResult(1, "", "error: Your local changes to the following files would be overwritten by merge:\n\ta.txt"),
            isRefusal: true);

        await Actions.PopCommand.ExecuteAsync(stash);

        Assert.True(_ui.Overlay.Toast!.IsWarning);
        Assert.True(_ui.Overlay.Toast.HasDetails);
        Assert.Equal(1, _ui.Stashes.Count);
    }

    [Fact]
    public async Task Drop_warns_with_the_command_and_how_to_get_it_back()
    {
        var stash = await OpenWithStashesAsync("audit log");

        var dialog = AskToDrop(stash);

        Assert.True(dialog.IsDanger);
        Assert.Equal("Drop stash audit log?", dialog.Title);
        Assert.Equal("git stash drop stash@{0}", dialog.Command);
        Assert.Contains(dialog.Callouts, callout => callout.Text == $"To get it back afterwards: git stash store -m \"On main: audit log\" {stash.Id}");
        Assert.Empty(_ui.H.Stash.DropCalls);

        Choose(dialog, "cancel");
        await Task.Delay(20);
        Assert.Empty(_ui.H.Stash.DropCalls);
    }

    [Fact]
    public async Task Confirming_drops_it_and_toasts_the_way_back()
    {
        var stash = await OpenWithStashesAsync("audit log");

        Choose(AskToDrop(stash), DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Stashes.Count == 0);

        Assert.Equal(0, Assert.Single(_ui.H.Stash.DropCalls));
        Assert.StartsWith("Dropped 'audit log'. To get it back, run: git stash store", _ui.Overlay.Toast?.Message);
    }

    [Fact]
    public async Task A_list_that_changed_before_confirming_drops_nothing_and_is_read_again()
    {
        var stash = await OpenWithStashesAsync("audit log");
        var dialog = AskToDrop(stash);
        _ui.H.Stash.Add(FakeStash.Make("made in a terminal")); // audit log is now stash@{1}

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Stashes.Count == 2);

        Assert.Empty(_ui.H.Stash.DropCalls);
        Assert.True(_ui.Overlay.Toast!.IsWarning);
        Assert.StartsWith("The stash list changed", _ui.Overlay.Toast.Message);
    }

    [Fact]
    public async Task Restore_and_drop_need_a_stash_and_an_open_repository()
    {
        var stash = FakeStash.Make("audit log");
        Assert.False(Actions.PopCommand.CanExecute(stash));
        Assert.Equal("Open a repository first.", Actions.ChangeHint);

        stash = await OpenWithStashesAsync("audit log");
        Assert.True(Actions.PopCommand.CanExecute(stash));
        Assert.True(Actions.DropCommand.CanExecute(stash));
        Assert.False(Actions.PopCommand.CanExecute(null));
        Assert.Null(Actions.ChangeHint);
    }

    [Fact]
    public async Task The_palette_lists_stashes_and_choosing_one_applies_it()
    {
        var stash = await OpenWithStashesAsync("audit log");

        var item = Assert.Single(PaletteSources.Stashes(_ui.Stashes));

        Assert.Equal(("Stashes", "Apply stash: audit log"), (item.Section, item.Label));
        Assert.Same(Actions.PopCommand, item.Command);
        Assert.Equal(stash, item.Parameter);
        Assert.Equal($"main · {_ui.Stashes.Rows[0].Age}", item.Detail);
    }

    [Fact]
    public async Task The_palette_loads_stashes_even_while_the_sidebar_is_hidden()
    {
        _ui.SidebarLists.IsActive = false;
        _ui.H.Stash.Add(FakeStash.Make("hidden"));
        await _ui.H.OpenAAsync();
        Assert.Empty(PaletteSources.Stashes(_ui.Stashes));

        await _ui.Stashes.EnsureLoadedAsync(evenWhenHidden: true);

        Assert.Equal("Apply stash: hidden", Assert.Single(PaletteSources.Stashes(_ui.Stashes)).Label);
    }
}
