using GitGui.App.ViewModels;
using GitGui.Application.Identity;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The switch dialog, the write as one mutation, its refusals, and the chip after it.</summary>
public sealed class IdentitySwitchTests
{
    // The sample repository commits as Test User and pushes to git@github.com:example/ledger-service.git.
    private static readonly SavedIdentity Hubot = new("hubot", "hubot", "c915@users.noreply.example.com",
        [new IdentityRoute("GitHub", "github.com-hubot", null)]);

    private readonly Ui _ui = new();

    private async Task OpenAsync(GitRepositoryStatus? status = null, params SavedIdentity[] saved)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, status ?? Harness.Status());
        _ui.H.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]) { Identities = saved.Length == 0 ? [Hubot] : saved };
        await _ui.H.Open.StartAsync();
        await Ui.UntilAsync(() => !_ui.Identity.IsLoading);
        await _ui.Identity.WhenReadAsync();
    }

    private async Task<DialogViewModel> ShowAsync()
    {
        _ui.Identity.Switch.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is IdentitySwitchForm);
        return _ui.Overlay.Dialog!;
    }

    private static DialogButton Apply(DialogViewModel dialog) => dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed);

    [Fact]
    public async Task The_dialog_lists_the_exact_changes_and_apply_writes_them_and_renames_the_chip()
    {
        await OpenAsync();
        var dialog = await ShowAsync();
        var form = (IdentitySwitchForm)dialog.Body!;

        Assert.Equal("Switch identity for a", dialog.Title);
        Assert.Equal("hubot", form.Selected?.Label);
        Assert.Equal(
            [("user.name", "Test User, this repository", "hubot"), ("user.email", "test@example.com, this repository", "c915@users.noreply.example.com")],
            form.Author.Select(row => (row.Label, row.From, row.To)));
        Assert.Equal(("origin", "git@github.com-hubot:example/ledger-service.git"), (form.Remotes[0].Label, form.Remotes[0].To));
        Assert.Equal(
            "git config --local user.name hubot\ngit config --local user.email c915@users.noreply.example.com\ngit remote set-url origin git@github.com-hubot:example/ledger-service.git",
            form.Commands);
        Assert.True(Apply(dialog).Command.CanExecute(null));

        Apply(dialog).Command.Execute(null);

        await Ui.UntilAsync(() => _ui.Overlay.Toast?.Message == "a now commits and pushes as hubot");
        Assert.Same(form.Plan!.Identity, Assert.Single(_ui.H.Identity.Applied).Identity);
        await Ui.UntilAsync(() => _ui.Identity.Text == "hubot · GitHub SSH" && !_ui.Identity.HasMismatch);
    }

    [Fact]
    public async Task An_operation_in_progress_is_named_and_apply_stays_disabled()
    {
        await OpenAsync(Harness.Status() with { InProgressOperation = GitOperationKind.Rebase });

        var dialog = await ShowAsync();

        Assert.Contains(dialog.Callouts, callout => callout.Text == "A rebase is in progress. Finish it, or abort it from the bar above, before switching identity.");
        Assert.False(Apply(dialog).Command.CanExecute(null));
    }

    [Fact]
    public async Task A_status_that_moved_after_the_dialog_opened_is_refused_and_nothing_is_written()
    {
        await OpenAsync();
        var dialog = await ShowAsync();
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(Harness.Modified("new.txt")));
        await _ui.H.Sessions.RefreshAsync();

        Apply(dialog).Command.Execute(null);

        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null && _ui.Overlay.Toast.Message.Contains("updated after you reviewed", StringComparison.Ordinal));
        Assert.Empty(_ui.H.Identity.Applied);
    }

    [Fact]
    public async Task A_repository_without_a_remote_changes_only_the_author_and_shows_the_url_form()
    {
        _ui.H.Identity.Identity = _ui.H.Identity.Identity with { Remotes = [] };
        await OpenAsync();

        var form = (IdentitySwitchForm)(await ShowAsync()).Body!;

        Assert.Empty(form.Remotes);
        Assert.Equal(("GitHub", "git@github.com-hubot:<owner>/<repo>.git"), (form.UrlForms[0].Service, form.UrlForms[0].Url));
        Assert.Equal("a now commits as hubot", IdentityWorkflow.Done(Harness.RepoA, form.Plan!));
    }

    [Fact]
    public async Task With_nothing_to_change_or_nothing_saved_apply_is_disabled()
    {
        _ui.H.Identity.Identity = _ui.H.Identity.Identity with
        {
            Author = new GitAuthor(FakeIdentity.Local("hubot"), FakeIdentity.Local("c915@users.noreply.example.com")),
            Remotes = [FakeIdentity.Ssh("origin", "git@github.com-hubot:c/r.git", "github.com-hubot", "ssh.github.com", 443)],
        };
        await OpenAsync();
        var dialog = await ShowAsync();
        var form = (IdentitySwitchForm)dialog.Body!;

        Assert.True(form.NothingToDo);
        Assert.Equal("This repository already commits and pushes as hubot.", form.NothingToDoText);
        Assert.False(Apply(dialog).Command.CanExecute(null));
    }

    [Fact]
    public async Task The_panel_and_the_palette_open_the_switch()
    {
        await OpenAsync();
        _ui.Identity.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
        _ui.Overlay.Dialog!.Buttons.Single(button => button.Label == "Switch identity…").Command.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is IdentitySwitchForm);
        _ui.Overlay.Dialog!.Buttons.Single(button => button.Label == "Cancel").Command.Execute(null);

        var row = PaletteSources.SwitchIdentity(_ui.Identity);
        Assert.Equal(("Commands", "Switch identity…"), (row.Section, row.Label));
        Assert.Null(row.Reason!());
    }
}
