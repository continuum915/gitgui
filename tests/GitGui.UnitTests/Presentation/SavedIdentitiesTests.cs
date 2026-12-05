using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The chip and panel name saved identities, the mismatch callout, and Settings → Identities.</summary>
public sealed class SavedIdentitiesTests
{
    // The sample repository commits as test@example.com and pushes to origin through the github.com alias.
    private static readonly SavedIdentity Work = new("work", "Test User", "test@example.com", [new IdentityRoute("GitHub", "github.com-work", null)]);

    private static readonly SavedIdentity Personal = new("personal", "Me", "me@example.com", [new IdentityRoute("GitHub", "github.com", null)]);

    private readonly Ui _ui = new();

    private async Task OpenAsync(params SavedIdentity[] saved)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        _ui.H.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]) { Identities = saved };
        await _ui.H.Open.StartAsync();
        await Ui.UntilAsync(() => !_ui.Identity.IsLoading);
        await _ui.Identity.WhenReadAsync();
    }

    private async Task<IdentityListViewModel> OpenIdentitiesAsync()
    {
        _ui.Identities.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Identities.List is { IsDetecting: false });
        return _ui.Identities.List!;
    }

    [Fact]
    public async Task The_chip_names_the_saved_identity_and_warns_when_origin_pushes_as_another()
    {
        await OpenAsync(Work, Personal);

        Assert.Equal("work · GitHub SSH", _ui.Identity.Text);
        Assert.True(_ui.Identity.HasMismatch);
        Assert.Equal("Commits are authored as work, but origin pushes with the key for personal. Click for details.", _ui.Identity.Tip);

        _ui.Identity.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var dialog = _ui.Overlay.Dialog!;
        var callout = Assert.Single(dialog.Callouts);
        Assert.Equal((CalloutKind.Warn, "Commits are authored as work, but origin pushes with the key for personal."), (callout.Kind, callout.Text));
        var panel = (IdentityPanelViewModel)dialog.Body!;
        Assert.Equal(("Saved identity", "work"), (panel.Author[2].Label, panel.Author[2].Value));
        Assert.Equal(("Saved identity", "personal"), (panel.Remotes[0].Rows[^1].Label, panel.Remotes[0].Rows[^1].Value));
    }

    [Fact]
    public async Task Without_saved_identities_the_chip_and_panel_are_as_before_and_nothing_warns()
    {
        await OpenAsync();

        Assert.Equal("Test User · GitHub SSH", _ui.Identity.Text);
        Assert.False(_ui.Identity.HasMismatch);
        Assert.Null(_ui.Identity.Match.Author);
    }

    [Fact]
    public async Task Saving_an_identity_in_settings_renames_the_chip_at_once()
    {
        await OpenAsync();
        var list = await OpenIdentitiesAsync();

        list.AddCommand.Execute(null);
        var form = list.Editor!;
        (form.Label, form.AuthorName, form.AuthorEmail) = ("work", "Test User", "test@example.com");
        form.Routes[0].SshHostAlias = "github.com";
        await form.SaveCommand.ExecuteAsync(null);

        Assert.True(list.IsListing);
        Assert.Equal("work", Assert.Single(list.Items).Label);
        await Ui.UntilAsync(() => _ui.Identity.Text == "work · GitHub SSH");
        Assert.Equal("work", _ui.H.Git.SavedStates[^1].Identities.Single().Label);
    }

    [Fact]
    public async Task A_refused_identity_keeps_the_editor_open_with_the_reason()
    {
        await OpenAsync(Work);
        var list = await OpenIdentitiesAsync();

        list.Items[0].EditCommand.Execute(null);
        list.Editor!.AuthorEmail = "";
        await list.Editor.SaveCommand.ExecuteAsync(null);

        Assert.True(list.IsEditing);
        Assert.Equal("Enter the email this identity commits with.", list.Editor.Problem);
        list.Editor.CancelCommand.Execute(null);
        Assert.True(list.IsListing);
        Assert.Equal("test@example.com", list.Items[0].Identity.AuthorEmail);
    }

    [Fact]
    public async Task With_nothing_saved_the_page_offers_what_it_detects_and_saves_only_what_is_reviewed()
    {
        _ui.H.SshConfig.Hosts.Add(new SshConfigHost("github.com", ["~/.ssh/id_ed25519_github"]));
        _ui.H.SshConfig.Hosts.Add(new SshConfigHost("github.com-hubot", ["~/.ssh/id_ed25519_hubot"]));
        await OpenAsync();

        var list = await OpenIdentitiesAsync();

        Assert.Equal(["Test User", "hubot"], list.Suggestions.Select(item => item.Label));
        Assert.Equal("GitHub via github.com", list.Suggestions[0].Routes);
        Assert.DoesNotContain(_ui.H.Git.SavedStates, state => state.Identities.Count > 0);

        list.Suggestions[1].RemoveCommand.Execute(null);
        list.Suggestions[0].EditCommand.Execute(null);
        Assert.Equal(("Suggested: Test User", "test@example.com"), (list.Editor!.Title, list.Editor.AuthorEmail));
        list.Editor.Label = "work";
        await list.Editor.SaveCommand.ExecuteAsync(null);

        Assert.False(list.HasSuggestions);
        Assert.Equal("work", Assert.Single(list.Items).Label);
    }

    [Fact]
    public async Task Removing_an_identity_forgets_it_and_the_chip_falls_back_to_the_author_name()
    {
        await OpenAsync(Work);
        Assert.Equal("work · GitHub SSH", _ui.Identity.Text);
        var list = await OpenIdentitiesAsync();

        list.Items[0].RemoveCommand.Execute(null);

        await Ui.UntilAsync(() => list.Items.Count == 0);
        Assert.True(list.IsEmpty);
        await Ui.UntilAsync(() => _ui.Identity.Text == "Test User · GitHub SSH");
    }

    [Fact]
    public async Task The_palette_row_opens_settings_on_the_identities_page()
    {
        var row = PaletteSources.Identities(_ui.Identities);

        Assert.Equal(("Commands", "Identities…"), (row.Section, row.Label));
        Assert.Null(row.Reason);
        row.Command.Execute(row.Parameter);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var body = Assert.IsType<SettingsBody>(_ui.Overlay.Dialog!.Body);
        Assert.True(body.IsIdentities);
        Assert.Same(_ui.Identities.List, body.Identities);
        Assert.Same(_ui.Identities, _ui.Shell.Toolbar.Identities);
    }

    [Fact]
    public async Task The_identities_list_is_made_only_when_its_page_is_shown_and_released_on_close()
    {
        _ui.Shell.Settings.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Shell.Settings.Body is not null);
        var body = _ui.Shell.Settings.Body!;
        Assert.Null(body.Identities);
        Assert.Null(_ui.Identities.List);

        body.Tabs.Single(tab => tab.Page == SettingsPage.Identities).SelectCommand.Execute(null);

        Assert.NotNull(body.Identities);
        Assert.Same(body.Identities, _ui.Identities.List);
        _ui.Overlay.DismissCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Identities.List is null);
    }
}
