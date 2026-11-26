using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Identity;

/// <summary>Remote URL rewrites and the switch plan.</summary>
public sealed class IdentitySwitchPlanTests
{
    private static readonly SavedIdentity Hubot = new("hubot", "hubot", "c915@users.noreply.example.com",
        [new IdentityRoute("GitHub", "github.com-hubot", null), new IdentityRoute("Azure DevOps", null, "octocat")]);

    [Theory]
    [InlineData("git@github.com:o/r.git", "github.com-work", "git@github.com-work:o/r.git")]
    [InlineData("github.com:o/r.git", "github.com-work", "github.com-work:o/r.git")]
    [InlineData("ssh://git@github.com/o/r.git", "github.com-work", "ssh://git@github.com-work/o/r.git")]
    [InlineData("ssh://git@git.example.org:2222/team/api", "work-git", "ssh://git@work-git:2222/team/api")]
    [InlineData("git+ssh://git@github.com/o/r.git", "gh", "git+ssh://git@gh/o/r.git")]
    [InlineData("git@github.com-work:o/r.git", "github.com-work", "git@github.com-work:o/r.git")]
    public void An_ssh_url_takes_the_alias_as_its_host_and_keeps_the_rest(string url, string alias, string expected) =>
        Assert.Equal(expected, RemoteUrls.WithHostAlias(RemoteUrls.Parse(url), alias));

    [Theory]
    [InlineData("https://dev.azure.com/octocat/tools/_git/app", "octocat", "https://octocat@dev.azure.com/octocat/tools/_git/app")]
    [InlineData("https://old@dev.azure.com/octocat/tools/_git/app", "octocat", "https://octocat@dev.azure.com/octocat/tools/_git/app")]
    [InlineData("https://old:secret@git.example.org:8443/a/b.git", "me@example.com", "https://me%40example.com@git.example.org:8443/a/b.git")]
    public void An_https_url_takes_the_user_name_and_drops_any_password(string url, string user, string expected) =>
        Assert.Equal(expected, RemoteUrls.WithUserName(RemoteUrls.Parse(url), user));

    private static RepositoryIdentity Repo(ConfigValue? name, ConfigValue? email, params RemoteIdentity[] remotes) =>
        new(new GitAuthor(name, email), remotes, FakeIdentity.GitSsh);

    [Fact]
    public void The_plan_sets_the_author_locally_and_rewrites_each_remote_on_a_service_the_identity_reaches()
    {
        var repo = Repo(FakeIdentity.Global("octocat"), FakeIdentity.Global("octocat@example.com"),
            FakeIdentity.Ssh("origin", "git@github.com:hubot/orders-api.git", "github.com", "github.com", 22),
            FakeIdentity.Https("azure", "https://dev.azure.com/octocat/tools/_git/app", "manager"),
            FakeIdentity.Ssh("lab", "git@gitlab.com:c/r.git", "gitlab.com", "gitlab.com", 22),
            new RemoteIdentity("disk", RemoteUrls.Parse(@"C:\backup\r.git"), null, null, null));

        var plan = IdentitySwitchPlan.For(repo, Hubot);

        Assert.Equal(
            [("user.name", "octocat, global config", "hubot"), ("user.email", "octocat@example.com, global config", "c915@users.noreply.example.com")],
            plan.Author.Select(change => (change.Key, change.From, change.To)));
        Assert.Equal(
            [
                ("origin", "git@github.com-hubot:hubot/orders-api.git", null),
                ("azure", "https://octocat@dev.azure.com/octocat/tools/_git/app", null),
                ("lab", null, "hubot has no SSH connection for GitLab."),
                ("disk", null, "No credentials to choose: not an SSH or HTTPS URL."),
            ],
            plan.Remotes.Select(remote => (remote.Remote, remote.To, remote.Reason)));
        Assert.Equal(
            [
                "git config --local user.name hubot",
                "git config --local user.email c915@users.noreply.example.com",
                "git remote set-url origin git@github.com-hubot:hubot/orders-api.git",
                "git remote set-url azure https://octocat@dev.azure.com/octocat/tools/_git/app",
            ],
            plan.Commands);
    }

    [Fact]
    public void What_is_already_so_is_left_out_and_a_token_url_is_never_rewritten()
    {
        var repo = Repo(FakeIdentity.Local("hubot"), FakeIdentity.Local("c915@users.noreply.example.com"),
            FakeIdentity.Ssh("origin", "git@github.com-hubot:c/r.git", "github.com-hubot", "ssh.github.com", 443),
            FakeIdentity.Https("token", "https://ghp_abcdefghijklmnop@github.com/c/r.git", "manager"));

        var plan = IdentitySwitchPlan.For(repo, Hubot with { Routes = [.. Hubot.Routes, new IdentityRoute("GitHub", null, "hubot")] });

        Assert.Empty(plan.Author);
        Assert.Equal("Already uses github.com-hubot.", plan.Remotes[0].Reason);
        Assert.Equal("The URL carries an access token; change it in a terminal.", plan.Remotes[1].Reason);
        Assert.False(plan.HasChanges);
    }

    [Fact]
    public void Without_a_remote_only_the_author_changes_and_the_url_forms_say_what_to_add()
    {
        var plan = IdentitySwitchPlan.For(Repo(null, null), Hubot with { AuthorName = "Hubot 915" });

        Assert.Empty(plan.Remotes);
        Assert.Equal("git config --local user.name \"Hubot 915\"", plan.Commands[0]);
        Assert.Equal(
            [("GitHub", "git@github.com-hubot:<owner>/<repo>.git"), ("Azure DevOps", "https://octocat@dev.azure.com/<organization>/<project>/_git/<repo>")],
            plan.UrlForms.Select(form => (form.Service, form.Url)));
    }
}
