using GitGui.App.ViewModels;
using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The status bar chip, the Identity panel's rows and the palette row.</summary>
public sealed class IdentityChipTests
{
    private readonly Ui _ui = new();

    private FakeIdentity Identity => _ui.H.Identity;

    private async Task OpenAsync(string root = Harness.RepoA)
    {
        _ui.H.Git.AddRepository(root, Harness.Status());
        await _ui.H.Sessions.OpenAsync(root);
        await Ui.UntilAsync(() => !_ui.Identity.IsLoading);
        await _ui.Identity.WhenReadAsync();
    }

    private static RepositoryIdentity With(GitAuthor? author = null, params RemoteIdentity[] remotes) =>
        new(author ?? new GitAuthor(FakeIdentity.Local("hubot"), FakeIdentity.Local("c@example.com")), remotes, FakeIdentity.GitSsh);

    private async Task<(DialogViewModel Dialog, IdentityPanelViewModel? Panel)> OpenPanelAsync()
    {
        _ui.Identity.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var dialog = _ui.Overlay.Dialog!;
        return (dialog, dialog.Body as IdentityPanelViewModel);
    }

    [Fact]
    public async Task The_chip_names_the_author_and_the_main_remotes_service_and_transport()
    {
        await OpenAsync();

        Assert.Equal("Test User · GitHub SSH", _ui.Identity.Text);
        Assert.Equal("Commits as Test User <test@example.com> · 1 remote. Click for details.", _ui.Identity.Tip);
        Assert.Equal("Repository identity: Test User · GitHub SSH", _ui.Identity.AutomationName);
    }

    [Theory]
    [InlineData("git@github.com-hubot:c/api.git", "github.com-hubot", "ssh.github.com", "hubot · GitHub SSH")]
    [InlineData("git@work-alias:c/api.git", "work-alias", "ssh.dev.azure.com", "hubot · Azure DevOps SSH")]
    [InlineData("git@git.internal:c/api.git", "git.internal", "git.internal", "hubot · SSH")]
    public async Task An_ssh_alias_is_named_after_the_host_it_resolves_to(string url, string alias, string hostName, string chip)
    {
        Identity.Identity = With(null, FakeIdentity.Ssh("origin", url, alias, hostName, 443, "~/.ssh/k"));
        await OpenAsync();

        Assert.Equal(chip, _ui.Identity.Text);
    }

    [Fact]
    public async Task Https_no_remote_no_author_and_origin_first()
    {
        Identity.Identity = With(null, FakeIdentity.Https("azure", "https://octocat@dev.azure.com/octocat/tools/_git/app", "manager", "me@example.com"));
        await OpenAsync();
        Assert.Equal("hubot · Azure DevOps HTTPS", _ui.Identity.Text);

        Identity.Identity = With(new GitAuthor(null, null));
        _ui.Identity.Reload();
        await _ui.Identity.WhenReadAsync();
        Assert.Equal("No author · no remote", _ui.Identity.Text);
        Assert.Equal("No author email set · no remote. Click for details.", _ui.Identity.Tip);

        Identity.Identity = With(null, FakeIdentity.Https("backup", "https://gitlab.com/c/api.git", "manager"), FakeIdentity.Ssh("origin", "git@github.com:c/api.git", "github.com", "github.com", 22));
        _ui.Identity.Reload();
        await _ui.Identity.WhenReadAsync();
        Assert.Equal("hubot · GitHub SSH", _ui.Identity.Text);
    }

    [Fact]
    public async Task The_identity_is_read_again_when_the_window_is_activated_and_nothing_is_read_before_a_repository_opens()
    {
        Assert.False(_ui.Identity.HasRepository);
        Assert.False(_ui.Identity.OpenCommand.CanExecute(null));
        Assert.Equal(0, Identity.ReadCalls);

        await OpenAsync();
        Assert.True(_ui.Identity.OpenCommand.CanExecute(null));
        var reads = Identity.ReadCalls;

        // Returning to the window re-reads even when the status is unchanged (config edited in a terminal, say).
        Identity.Identity = With(null);
        _ui.Shell.Activated();
        await Ui.UntilAsync(() => _ui.Identity.Text == "hubot · no remote");
        Assert.True(Identity.ReadCalls > reads);
    }

    [Fact]
    public async Task Another_repositorys_identity_never_shows_while_the_new_one_is_read()
    {
        await OpenAsync();
        var release = new TaskCompletionSource();
        Identity.Hook = _ => release.Task;
        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status());

        await _ui.H.Sessions.OpenAsync(Harness.RepoB);
        await Ui.UntilAsync(() => _ui.Identity.IsLoading);

        Assert.Equal("Reading identity…", _ui.Identity.Text);
        release.SetResult();
        await Ui.UntilAsync(() => !_ui.Identity.IsLoading);
        Assert.Equal("Test User · GitHub SSH", _ui.Identity.Text);
    }

    [Fact]
    public async Task A_failed_read_says_so_on_the_chip_and_in_the_panel()
    {
        Identity.Failure = new InvalidOperationException("config is unreadable");
        await OpenAsync();

        Assert.Equal("Identity unavailable", _ui.Identity.Text);
        Assert.Equal("config is unreadable", _ui.Identity.Tip);
        var (dialog, panel) = await OpenPanelAsync();
        Assert.Null(panel);
        Assert.Contains(dialog.Callouts, callout => callout.IsDanger && callout.Text.Contains("config is unreadable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_panel_shows_the_author_with_its_scope_and_each_remote_with_how_it_signs_in()
    {
        Identity.Identity = new RepositoryIdentity(
            new GitAuthor(FakeIdentity.Local("hubot"), FakeIdentity.Global("octocat@example.com")),
            [
                FakeIdentity.Ssh("origin", "git@github.com-hubot:c/api.git", "github.com-hubot", "ssh.github.com", 443, "~/.ssh/id_ed25519_hubot"),
                FakeIdentity.Https("azure", "https://octocat@dev.azure.com/octocat/tools/_git/app", "manager", "me@example.com"),
                new RemoteIdentity("broken", RemoteUrls.Parse("git@nowhere:x.git"), null, "ssh -G failed: Bad configuration option", null),
                FakeIdentity.Https("plain", "https://example.org/r.git", null),
                new RemoteIdentity("disk", RemoteUrls.Parse(@"C:\src\backup.git"), null, null, null),
            ],
            FakeIdentity.GitSsh);
        await OpenAsync();

        var (dialog, panel) = await OpenPanelAsync();

        Assert.Equal("Repository identity", dialog.Title);
        Assert.Equal(Harness.RepoA, dialog.Subtitle);
        Assert.Equal(
            [("Name", "hubot", "from this repository · .git/config"), ("Email", "octocat@example.com", "from global config · C:/Users/test/.gitconfig")],
            panel!.Author.Select(row => (row.Label, row.Value, row.Detail!)));

        var origin = panel.Remotes[0];
        Assert.Equal(("origin", "GitHub SSH", "git@github.com-hubot:c/api.git"), (origin.Name, origin.Kind, origin.Url));
        Assert.Equal(
            [
                ("Connects to", "git@ssh.github.com:443", "through the host alias github.com-hubot"),
                ("Key file", "~/.ssh/id_ed25519_hubot", "Only this key is offered."),
                ("ssh", FakeIdentity.GitSsh.Program, "the ssh that comes with Git"),
            ],
            origin.Rows.Select(row => (row.Label, row.Value, row.Detail)));

        var azure = panel.Remotes[1];
        Assert.Equal("Azure DevOps HTTPS", azure.Kind);
        Assert.Equal([("Credential helper", "manager"), ("Stored login", "me@example.com")], azure.Rows.Select(row => (row.Label, row.Value)));

        var broken = Assert.Single(panel.Remotes[2].Rows, row => row.IsWarning);
        Assert.Equal("Couldn't resolve this host: ssh -G failed: Bad configuration option", broken.Value);
        Assert.True(Assert.Single(panel.Remotes[3].Rows).IsWarning);
        Assert.Equal(("local folder", "None needed"), (panel.Remotes[4].Kind, Assert.Single(panel.Remotes[4].Rows).Value));
    }

    [Fact]
    public async Task An_unset_author_is_a_warning_and_no_remote_is_explained()
    {
        Identity.Identity = With(new GitAuthor(null, FakeIdentity.Local("c@example.com")));
        await OpenAsync();

        var (_, panel) = await OpenPanelAsync();

        Assert.True(panel!.Author[0].IsWarning);
        Assert.Equal("Not set", panel.Author[0].Value);
        Assert.False(panel.HasRemotes);
    }

    [Fact]
    public async Task The_palette_row_opens_the_panel_and_is_dimmed_without_a_repository()
    {
        var row = PaletteSources.Identity(_ui.Identity);
        Assert.Equal(("Commands", "Repository identity…"), (row.Section, row.Label));
        Assert.Equal("Open a repository first", row.Reason!());

        await OpenAsync();
        Assert.Null(row.Reason!());
        row.Command.Execute(row.Parameter);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
    }
}
