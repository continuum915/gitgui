using GitGui.Domain.Identity;

namespace GitGui.UnitTests.Identity;

/// <summary>Which stored HTTPS logins Git would use for a remote.</summary>
public sealed class StoredLoginsTests
{
    // A typical store (names invented): an Azure DevOps login per organisation, two GitHub logins.
    private static readonly StoredLogin[] Store =
    [
        new("git:https://dev.azure.com/contoso", "someone@example.com"),
        new("git:https://github.com", "octocat"),
        new("git:https://octocat@github.com", "octocat"),
        new("git:https://work@github.com", "work"),
        new("LegacyGeneric:target=git:https://github.com", "ignored"),
        new("git:https://gitlab.example.com:8443", "self-hosted"),
    ];

    private static IReadOnlyList<string> Match(string url, bool useHttpPath = false) =>
        StoredLogins.Matching(Store, RemoteUrls.Parse(url), useHttpPath);

    [Fact]
    public void Azure_devops_matches_the_organisation_login_with_use_http_path_and_ignores_the_organisation_in_the_user()
    {
        Assert.Equal(["someone@example.com"], Match("https://contoso@dev.azure.com/contoso/tools/_git/gitapp", useHttpPath: true));
        Assert.Empty(Match("https://contoso@dev.azure.com/contoso/tools/_git/gitapp", useHttpPath: false));
        Assert.Empty(Match("https://fabrikam@dev.azure.com/fabrikam/p/_git/r", useHttpPath: true));
        Assert.Empty(Match("https://dev.azure.com/contosoextra/p/_git/r", useHttpPath: true));
    }

    [Fact]
    public void A_url_without_a_user_takes_the_host_login_only()
    {
        Assert.Equal(["octocat"], Match("https://github.com/o/r.git"));
    }

    [Fact]
    public void A_url_with_a_user_takes_only_logins_in_that_name_most_specific_first()
    {
        Assert.Equal(["octocat"], Match("https://octocat@github.com/o/r.git"));
        Assert.Equal(["work"], Match("https://work@github.com/o/r.git"));
        Assert.Empty(Match("https://nobody@github.com/o/r.git"));
    }

    [Fact]
    public void The_port_must_match_and_non_https_remotes_match_nothing()
    {
        Assert.Equal(["self-hosted"], Match("https://gitlab.example.com:8443/g/r.git"));
        Assert.Empty(Match("https://gitlab.example.com/g/r.git"));
        Assert.Empty(Match("git@github.com:o/r.git"));
    }

    [Fact]
    public void A_masked_token_user_matches_nothing()
    {
        Assert.Empty(Match("https://ghp_abcdefghijklmnopqrstuvwxyz0123456789@github.com/o/r.git"));
    }
}
