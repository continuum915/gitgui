using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Clone URL hints: an Azure DevOps project or browser page pasted as a clone URL gets the repository's clone URL suggested.</summary>
public sealed class CloneUrlHintTests
{
    [Theory]
    [InlineData("https://dev.azure.com/octocat/Modeler", "https://dev.azure.com/octocat/Modeler/_git/Modeler")]
    [InlineData("https://dev.azure.com/octocat/Modeler/", "https://dev.azure.com/octocat/Modeler/_git/Modeler")]
    [InlineData("https://octocat@dev.azure.com/octocat/Modeler", "https://octocat@dev.azure.com/octocat/Modeler/_git/Modeler")]
    [InlineData("https://dev.azure.com/octocat/My%20Project/_boards/board", "https://dev.azure.com/octocat/My%20Project/_git/My%20Project")]
    [InlineData("https://contoso.visualstudio.com/Tools", "https://contoso.visualstudio.com/Tools/_git/Tools")]
    [InlineData("https://dev.azure.com/octocat/Modeler/_git", "https://dev.azure.com/octocat/Modeler/_git/Modeler")]
    public void A_project_page_suggests_the_repository_named_after_the_project(string url, string suggested)
    {
        var hint = CloneUrlHints.For(url);

        Assert.NotNull(hint);
        Assert.Equal(suggested, hint.Suggested);
        Assert.Contains("project page, not a repository", hint.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://dev.azure.com/octocat/Modeler/_git/engine?path=/src/main.cpp", "https://dev.azure.com/octocat/Modeler/_git/engine")]
    [InlineData("https://dev.azure.com/octocat/Modeler/_git/engine/pullrequest/12", "https://dev.azure.com/octocat/Modeler/_git/engine")]
    [InlineData("https://contoso.visualstudio.com/Tools/_git/api?version=GBmain", "https://contoso.visualstudio.com/Tools/_git/api")]
    public void A_page_inside_a_repository_suggests_the_repository_itself(string url, string suggested)
    {
        var hint = CloneUrlHints.For(url);

        Assert.NotNull(hint);
        Assert.Equal(suggested, hint.Suggested);
        Assert.Contains("page inside the repository", hint.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://dev.azure.com/octocat/Modeler/_git/Modeler")]
    [InlineData("https://octocat@dev.azure.com/octocat/Modeler/_git/Modeler")]
    [InlineData("https://dev.azure.com/octocat/_git/Modeler")]
    [InlineData("https://dev.azure.com/octocat")]
    [InlineData("git@ssh.dev.azure.com:v3/octocat/Modeler/Modeler")]
    [InlineData("https://github.com/acme/ledger")]
    [InlineData(@"C:\src\ledger")]
    [InlineData("")]
    [InlineData("not a url")]
    public void Clone_urls_and_other_hosts_get_no_hint(string url) => Assert.Null(CloneUrlHints.For(url));

    [Fact]
    public void A_not_found_clone_of_a_project_page_names_the_repository_url()
    {
        var error = CloneFailure.For(
            "https://dev.azure.com/octocat/Modeler",
            new GitCommandResult(128, "", "fatal: repository 'https://dev.azure.com/octocat/Modeler/' not found\n"));

        Assert.Equal(
            "https://dev.azure.com/octocat/Modeler was not found, or you do not have access to it. This is an Azure DevOps project page, not a repository; "
            + "try https://dev.azure.com/octocat/Modeler/_git/Modeler, or copy the URL from Repos > Clone.",
            error.Message);
    }
}
