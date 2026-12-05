using GitGui.Domain.App;
using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>Saved identities kept with the preferences, checked before saving, and detected from reads only.</summary>
public sealed class SavedIdentitiesWorkflowTests
{
    private static readonly SavedIdentity Hubot = new("hubot", "hubot", "c@users.noreply.example.com",
        [new IdentityRoute("GitHub", "github.com-hubot", null)]);

    private readonly Harness _h = new();

    private async Task StartAsync(params SavedIdentity[] saved)
    {
        _h.Git.State = new AppState(null, [Harness.RepoA, Harness.RepoB]) { Identities = saved };
        await _h.Open.StartAsync();
    }

    [Fact]
    public async Task The_start_up_load_supplies_the_list_and_a_save_keeps_every_other_preference()
    {
        _h.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]) { Settings = new AppSettings { Theme = ThemePreference.Dark }, Identities = [Hubot] };
        _h.Git.AddRepository(Harness.RepoA, Harness.Status());
        await _h.Open.StartAsync();
        Assert.Equal("hubot", Assert.Single(_h.SavedIdentities.Identities).Label);
        var changed = 0;
        _h.SavedIdentities.Changed += (_, _) => changed++;

        var result = await _h.SavedIdentities.SaveAsync(null, new("  octocat ", "octocat", " p@example.com ", [new IdentityRoute(" Azure DevOps ", "", " octocat ")]));

        Assert.True(result.Changed);
        Assert.Equal(1, changed);
        var saved = _h.Git.SavedStates[^1];
        Assert.Equal((ThemePreference.Dark, Harness.RepoA), (saved.Settings!.Theme, saved.CurrentRepositoryPath));
        Assert.Equal(["hubot", "octocat"], saved.Identities.Select(identity => identity.Label));
        Assert.Equal(new IdentityRoute("Azure DevOps", null, "octocat"), saved.Identities[1].Routes.Single());
        Assert.Equal("p@example.com", saved.Identities[1].AuthorEmail);
    }

    [Fact]
    public async Task Editing_replaces_in_place_and_removing_forgets_only_that_identity()
    {
        await StartAsync(Hubot, new SavedIdentity("octocat", "octocat", "p@example.com", []));
        var first = _h.SavedIdentities.Identities[0];

        await _h.SavedIdentities.SaveAsync(first, first with { Label = "work" });
        Assert.Equal(["work", "octocat"], _h.SavedIdentities.Identities.Select(identity => identity.Label));

        await _h.SavedIdentities.RemoveAsync(_h.SavedIdentities.Identities[1]);
        Assert.Equal("work", Assert.Single(_h.Git.SavedStates[^1].Identities).Label);
    }

    [Theory]
    [InlineData("", "c@example.com", "github.com", null, "Give the identity a label.")]
    [InlineData("hubot", "c@example.com", "github.com", null, "There is already an identity called hubot.")]
    [InlineData("work", "", "github.com", null, "Enter the email this identity commits with.")]
    [InlineData("work", "not an email", "github.com", null, "not an email is not an email address.")]
    [InlineData("work", "w@example.com", "github.com", "w", "For GitHub, enter either an SSH host alias or an HTTPS user name.")]
    [InlineData("work", "w@example.com", "github com", null, "github com is not a host alias.")]
    [InlineData("work", "w@example.com", "bad-alias", null, "ssh could not resolve the host alias bad-alias: ssh -G failed: Bad configuration option")]
    public async Task A_refused_identity_says_why_and_saves_nothing(string label, string email, string? alias, string? user, string problem)
    {
        await StartAsync(Hubot);
        _h.Identity.HostProblems["bad-alias"] = "ssh -G failed: Bad configuration option";
        var saves = _h.Git.SavedStates.Count;

        var result = await _h.SavedIdentities.SaveAsync(null, new(label, "Work", email, [new IdentityRoute("GitHub", alias, user)]));

        Assert.True(result.Refused);
        Assert.Equal(problem, result.Warning);
        Assert.Equal(saves, _h.Git.SavedStates.Count);
    }

    [Fact]
    public async Task A_failed_save_keeps_the_list_and_warns()
    {
        await StartAsync(Hubot);
        _h.Git.SaveFailure = new IOException("disk full");

        var result = await _h.SavedIdentities.RemoveAsync(_h.SavedIdentities.Identities[0]);

        Assert.False(result.Refused);
        Assert.Equal("Saved identities could not be saved: disk full", result.Warning);
        Assert.Single(_h.SavedIdentities.Identities);
    }

    [Fact]
    public async Task Detection_reads_the_ssh_config_and_the_recent_repositories_and_skips_labels_already_saved()
    {
        await StartAsync();
        _h.SshConfig.Hosts.AddRange(
        [
            new SshConfigHost("github.com", ["~/.ssh/id_ed25519_github"]),
            new SshConfigHost("github.com-hubot", ["~/.ssh/id_ed25519_hubot"]),
            new SshConfigHost("bare", []),
        ]);
        _h.Identity.ByPath[Harness.RepoA] = new RepositoryIdentity(
            new GitAuthor(FakeIdentity.Global("octocat"), FakeIdentity.Global("p@example.com")),
            [FakeIdentity.Ssh("origin", "git@github.com:octocat/echo3d.git", "github.com", "github.com", 22)], null);
        _h.Identity.ByPath[Harness.RepoB] = new RepositoryIdentity(
            new GitAuthor(FakeIdentity.Local("hubot"), FakeIdentity.Local("c@users.noreply.example.com")), [], null);

        var suggestions = await _h.SavedIdentities.DetectAsync();

        Assert.Equal(["octocat", "hubot"], suggestions.Select(suggestion => suggestion.Label));
        Assert.Equal("GitHub via github.com-hubot", suggestions[1].Routes.Single().ToString());
        Assert.Equal(["github.com", "github.com-hubot"], _h.Identity.ResolvedHosts);
        Assert.Empty(_h.Git.SavedStates); // suggestions are never saved silently

        await _h.SavedIdentities.SaveAsync(null, suggestions[1]);
        Assert.Equal(["octocat"], (await _h.SavedIdentities.DetectAsync()).Select(suggestion => suggestion.Label));
    }

    [Fact]
    public async Task No_ssh_config_means_no_suggestions_and_no_reads()
    {
        await StartAsync();

        Assert.Empty(await _h.SavedIdentities.DetectAsync());
        Assert.Equal(0, _h.Identity.ReadCalls);
    }
}
