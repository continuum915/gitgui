using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Identity;

/// <summary>Matching a repository to saved identities, the mismatch, ~/.ssh/config hosts and detection.</summary>
public sealed class SavedIdentityTests
{
    private static readonly SavedIdentity Hubot = new("hubot", "hubot", "c915@users.noreply.example.com",
        [new IdentityRoute("GitHub", "github.com-hubot", null)]);

    private static readonly SavedIdentity Octocat = new("octocat", "octocat", "octocat@users.noreply.example.com",
        [new IdentityRoute("GitHub", "github.com", null), new IdentityRoute("Azure DevOps", null, "octocat")]);

    private static RepositoryIdentity Repo(string? email, params RemoteIdentity[] remotes) =>
        new(new GitAuthor(FakeIdentity.Local("someone"), email is null ? null : FakeIdentity.Local(email)), remotes, FakeIdentity.GitSsh);

    private static RemoteIdentity GitHub(string name, string alias) =>
        FakeIdentity.Ssh(name, $"git@{alias}:o/r.git", alias, "ssh.github.com", 443, $"~/.ssh/id_ed25519_{alias}");

    [Fact]
    public void The_author_matches_by_email_and_an_ssh_remote_by_its_host_alias()
    {
        var match = IdentityMatch.For(Repo("C915@users.noreply.example.com", GitHub("origin", "github.com-hubot")), [Octocat, Hubot]);

        Assert.Equal("hubot", match.Author?.Label);
        Assert.Equal("hubot", Assert.Single(match.Remotes).Identity.Label);
        Assert.Null(match.Mismatch);
        Assert.Null(match.MismatchText);
    }

    [Fact]
    public void Halves_that_match_different_identities_are_a_mismatch_in_the_specs_words()
    {
        var match = IdentityMatch.For(Repo("c915@users.noreply.example.com", GitHub("origin", "github.com")), [Octocat, Hubot]);

        Assert.Equal("Commits are authored as hubot, but origin pushes with the key for octocat.", match.MismatchText);
    }

    [Fact]
    public void An_https_remote_matches_by_service_and_the_url_user_or_a_stored_login_and_says_login()
    {
        var azure = FakeIdentity.Https("azure", "https://octocat@dev.azure.com/octocat/tools/_git/app", "manager");
        var stored = FakeIdentity.Https("backup", "https://dev.azure.com/octocat/tools/_git/app", "manager", "octocat");
        var otherService = FakeIdentity.Https("lab", "https://octocat@gitlab.com/octocat/app.git", "manager");

        var match = IdentityMatch.For(Repo("c915@users.noreply.example.com", azure, stored, otherService), [Octocat, Hubot]);

        Assert.Equal(["azure", "backup"], match.Remotes.Select(item => item.Remote.Name));
        Assert.Equal("Commits are authored as hubot, but azure pushes with the login for octocat.", match.MismatchText);
    }

    [Fact]
    public void Origin_is_named_first_and_unknown_halves_never_warn()
    {
        var match = IdentityMatch.For(Repo("c915@users.noreply.example.com", GitHub("backup", "github.com"), GitHub("origin", "github.com")), [Octocat, Hubot]);
        Assert.Equal("origin", match.Mismatch?.Remote.Name);

        Assert.Null(IdentityMatch.For(Repo("stranger@example.com", GitHub("origin", "github.com")), [Octocat, Hubot]).Mismatch);
        Assert.Null(IdentityMatch.For(Repo(null, GitHub("origin", "github.com")), [Octocat]).Mismatch);
        Assert.Null(IdentityMatch.For(Repo("c915@users.noreply.example.com", GitHub("origin", "gitlab-work")), [Octocat, Hubot]).Mismatch);
        Assert.Same(IdentityMatch.None, IdentityMatch.For(Repo("c915@users.noreply.example.com"), []));
    }

    [Theory]
    [InlineData("github.com", "GitHub")]
    [InlineData("github.com-hubot", "GitHub")]
    [InlineData("contoso.visualstudio.com", "Azure DevOps")]
    [InlineData("ssh.dev.azure.com", "Azure DevOps")]
    [InlineData("git.internal", null)]
    public void Hosting_services_are_named_by_host(string host, string? service) => Assert.Equal(service, HostingServices.Name(host));

    [Fact]
    public void Ssh_config_hosts_are_the_aliases_without_wildcards_with_their_key_files()
    {
        const string config = """
            # personal
            Host github.com
              HostName github.com
              IdentityFile ~/.ssh/id_ed25519_github
              IdentitiesOnly yes

            Host github.com-hubot work
                HostName ssh.github.com
                Port 443
                IdentityFile="~/.ssh/id_ed25519_hubot"
            Host *.internal !bastion
              IdentityFile ~/.ssh/internal
            Match host example.org
              IdentityFile ~/.ssh/matched
            Host GitHub.com
              IdentityFile ~/.ssh/second
            """;

        var hosts = SshConfigHosts.Parse(config.Replace("\n", "\r\n"));

        Assert.Equal(
            [("github.com", "~/.ssh/id_ed25519_github|~/.ssh/second"), ("github.com-hubot", "~/.ssh/id_ed25519_hubot"), ("work", "~/.ssh/id_ed25519_hubot")],
            hosts.Select(host => (host.Alias, string.Join("|", host.IdentityFiles))));
    }

    [Fact]
    public void Detection_pairs_each_alias_with_the_author_whose_repository_uses_it_or_whose_name_it_carries()
    {
        DetectedHost[] hosts =
        [
            new("github.com", "github.com", ["~/.ssh/id_ed25519_github"]),
            new("github.com-hubot", "ssh.github.com", ["~/.ssh/id_ed25519_hubot"]),
            new("gitlab-work", "gitlab.com", ["~/.ssh/id_rsa_work"]),
            new("no-key", "example.org", []),
        ];
        var octocat = new RepositoryIdentity(
            new GitAuthor(FakeIdentity.Global("octocat"), FakeIdentity.Global("octocat@users.noreply.example.com")),
            [GitHub("origin", "github.com")], FakeIdentity.GitSsh);
        var azure = new RepositoryIdentity(octocat.Author, [FakeIdentity.Https("origin", "https://octocat@dev.azure.com/octocat/tools/_git/app", "manager")], null);
        var hubot = new RepositoryIdentity(
            new GitAuthor(FakeIdentity.Local("hubot"), FakeIdentity.Local("123+hubot@users.noreply.example.com")), [], null);

        var suggestions = IdentityDetection.Suggest(hosts, [octocat, azure, hubot]);

        Assert.Equal(3, suggestions.Count);
        Assert.Equal(("octocat", "octocat@users.noreply.example.com"), (suggestions[0].Label, suggestions[0].AuthorEmail));
        Assert.Equal(["GitHub via github.com", "Azure DevOps as octocat"], suggestions[0].Routes.Select(route => route.ToString()));
        Assert.Equal(("hubot", "123+hubot@users.noreply.example.com"), (suggestions[1].Label, suggestions[1].AuthorEmail));
        Assert.Equal(["GitHub via github.com-hubot"], suggestions[1].Routes.Select(route => route.ToString()));
        Assert.Equal(("work", "", "GitLab via gitlab-work"), (suggestions[2].Label, suggestions[2].AuthorEmail, suggestions[2].Routes.Single().ToString()));
    }

    [Fact]
    public void Two_aliases_paired_with_one_email_become_one_suggestion()
    {
        DetectedHost[] hosts = [new("github.com", "github.com", ["~/.ssh/a"]), new("gitlab.com", "gitlab.com", ["~/.ssh/b"])];
        var repo = new RepositoryIdentity(
            new GitAuthor(FakeIdentity.Global("octocat"), FakeIdentity.Global("octocat@example.com")),
            [GitHub("origin", "github.com"), FakeIdentity.Ssh("lab", "git@gitlab.com:o/r.git", "gitlab.com", "gitlab.com", 22, "~/.ssh/b")], FakeIdentity.GitSsh);

        var suggestion = Assert.Single(IdentityDetection.Suggest(hosts, [repo]));

        Assert.Equal(["GitHub via github.com", "GitLab via gitlab.com"], suggestion.Routes.Select(route => route.ToString()));
    }
}
