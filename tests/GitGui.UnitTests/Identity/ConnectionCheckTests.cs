using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Identity;

/// <summary>What ssh -T and git ls-remote say, put into words, and the mismatch a check can show.</summary>
public sealed class ConnectionCheckTests
{
    [Theory]
    [InlineData("Hi hubot! You've successfully authenticated, but GitHub does not provide shell access.", "hubot")]
    [InlineData("Pseudo-terminal will not be allocated\nHi octocat! You've successfully authenticated, but GitHub does not provide shell access.", "octocat")]
    [InlineData("Hi acme/api! You've successfully authenticated, but GitHub does not provide shell access.", "acme/api")]
    public void Github_names_the_account_it_accepted(string output, string account)
    {
        var check = ConnectionChecks.FromGitHubSsh(1, output, "github.com-hubot", "~/.ssh/id_ed25519_hubot");

        Assert.Equal((true, account, $"Authenticated as {account}"), (check.Accepted, check.Account, check.Message));
    }

    [Theory]
    [InlineData("git@github.com: Permission denied (publickey).", "~/.ssh/id_ed25519_github", "The server refused the key id_ed25519_github.")]
    [InlineData("git@github.com: Permission denied (publickey).", null, "The server refused every key ssh offered.")]
    [InlineData("No ED25519 host key is known for github.com and you have requested strict checking.\nHost key verification failed.", null, "This computer does not know github.com's host key yet. Run ssh -T git@github.com once in a terminal to check and accept it.")]
    [InlineData("ssh: Could not resolve hostname github.com: Name or service not known", null, "Could not reach github.com.")]
    [InlineData("kex_exchange_identification: read: Connection reset", null, "ssh could not connect to github.com (exit code 255).")]
    public void A_refused_or_failed_ssh_check_says_why_and_keeps_the_output(string output, string? key, string message)
    {
        var check = ConnectionChecks.FromGitHubSsh(255, output, "github.com", key);

        Assert.False(check.Accepted);
        Assert.Null(check.Account);
        Assert.Equal(message, check.Message);
        Assert.Equal(output.Trim(), check.Details);
    }

    [Theory]
    [InlineData(0, "abc123\trefs/heads/main", true, "Connected: the server accepted the sign-in and listed the branches.")]
    [InlineData(128, "fatal: Authentication failed for 'https://dev.azure.com/octocat/tools/_git/app/'", false, "dev.azure.com did not accept the sign-in.")]
    [InlineData(128, "fatal: could not read Username for 'https://dev.azure.com': terminal prompts disabled", false, "dev.azure.com did not accept the sign-in.")]
    [InlineData(128, "remote: Public key authentication failed.\nfatal: Could not read from remote repository.", false, "dev.azure.com did not accept the sign-in.")]
    [InlineData(128, "remote: TF401019: The Git repository with name or identifier app does not exist.\nfatal: repository 'https://dev.azure.com/octocat/tools/_git/app/' not found", false, "The repository was not found, or this account cannot see it.")]
    [InlineData(128, "fatal: unable to access 'https://dev.azure.com/': Could not resolve host: dev.azure.com", false, "Could not reach dev.azure.com.")]
    [InlineData(128, "fatal: something else", false, "Git could not connect to dev.azure.com.")]
    public void Ls_remote_says_whether_the_sign_in_works(int exitCode, string output, bool accepted, string message)
    {
        var check = ConnectionChecks.FromLsRemote(exitCode, output, "dev.azure.com");

        Assert.Equal((accepted, null, message), (check.Accepted, check.Account, check.Message));
    }

    [Fact]
    public void A_check_that_names_another_account_than_the_authors_identity_is_a_mismatch()
    {
        var hubot = new SavedIdentity("work", "hubot", "c@example.com", []);
        var match = new IdentityMatch(hubot, []);
        var origin = FakeIdentity.Ssh("origin", "git@github.com:o/r.git", "github.com", "github.com", 22);

        Assert.Equal("origin accepted the key as octocat, but this repository commits as work.", match.CheckMismatchText(origin, new ConnectionCheck(true, "octocat", "")));
        Assert.Null(match.CheckMismatchText(origin, new ConnectionCheck(true, "Hubot", "")));
        Assert.Null(match.CheckMismatchText(origin, new ConnectionCheck(true, null, "")));
        Assert.Null(IdentityMatch.None.CheckMismatchText(origin, new ConnectionCheck(true, "octocat", "")));
    }
}
