using GitGui.Domain.Identity;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests.Identity;

/// <summary>Reading remote URLs, config scopes, ssh -G output and ssh commands.</summary>
public sealed class IdentityParsingTests
{
    [Theory]
    [InlineData("git@github.com:octocat/echo3d.git", RemoteTransport.Ssh, "github.com", "git", null, "octocat/echo3d.git")]
    [InlineData("git@github.com-hubot:hubot/api.git", RemoteTransport.Ssh, "github.com-hubot", "git", null, "hubot/api.git")]
    [InlineData("github.com:o/r.git", RemoteTransport.Ssh, "github.com", null, null, "o/r.git")]
    [InlineData("ssh://git@ssh.github.com:443/o/r.git", RemoteTransport.Ssh, "ssh.github.com", "git", 443, "o/r.git")]
    [InlineData("git+ssh://me@host/srv/r.git", RemoteTransport.Ssh, "host", "me", null, "srv/r.git")]
    [InlineData("https://octocat@dev.azure.com/octocat/tools/_git/gitapp", RemoteTransport.Https, "dev.azure.com", "octocat", null, "octocat/tools/_git/gitapp")]
    [InlineData("https://github.com/o/r.git", RemoteTransport.Https, "github.com", null, null, "o/r.git")]
    [InlineData("http://localhost:8080/r", RemoteTransport.Https, "localhost", null, 8080, "r")]
    [InlineData("git://example.org/r.git", RemoteTransport.Other, "example.org", null, null, "r.git")]
    [InlineData("file:///C:/src/r.git", RemoteTransport.Local, null, null, null, "C:/src/r.git")]
    [InlineData("C:\\src\\remote.git", RemoteTransport.Local, null, null, null, "C:\\src\\remote.git")]
    [InlineData("C:/src/remote.git", RemoteTransport.Local, null, null, null, "C:/src/remote.git")]
    [InlineData("../other", RemoteTransport.Local, null, null, null, "../other")]
    [InlineData("/srv/git/r.git", RemoteTransport.Local, null, null, null, "/srv/git/r.git")]
    [InlineData("[::1]:o/r.git", RemoteTransport.Ssh, "::1", null, null, "o/r.git")]
    public void A_remote_url_is_taken_apart_as_git_reads_it(string url, RemoteTransport transport, string? host, string? user, int? port, string path)
    {
        var parsed = RemoteUrls.Parse(url);

        Assert.Equal((transport, host, user, port, path), (parsed.Transport, parsed.Host, parsed.User, parsed.Port, parsed.Path));
        Assert.Equal(url, parsed.Text);
    }

    [Theory]
    [InlineData("https://octocat:s3cret@dev.azure.com/o/p/_git/r", "https://octocat@dev.azure.com/o/p/_git/r", "octocat")]
    [InlineData("https://ghp_abcdefghijklmnopqrstuvwxyz0123456789@github.com/o/r.git", "https://***@github.com/o/r.git", "***")]
    [InlineData("https://x:ghp_token@github.com/o/r.git", "https://x@github.com/o/r.git", "x")]
    [InlineData("https://github_pat_11AAAA@github.com/o/r.git", "https://***@github.com/o/r.git", "***")]
    public void A_password_is_removed_and_a_token_in_the_user_name_masked(string url, string shown, string user)
    {
        var parsed = RemoteUrls.Parse(url);

        Assert.Equal(shown, parsed.Text);
        Assert.Equal(user, parsed.User);
        Assert.DoesNotContain("s3cret", parsed.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("local\tfile:.git/config\thubot\n", "hubot", ConfigScope.Local, ".git/config")]
    [InlineData("global\tfile:C:/Users/me/.gitconfig\toctocat\n", "octocat", ConfigScope.Global, "C:/Users/me/.gitconfig")]
    [InlineData("global\tfile:C:/Users/me/.gitconfig-work\tWork Name\n", "Work Name", ConfigScope.Global, "C:/Users/me/.gitconfig-work")]
    [InlineData("system\tfile:\"C:/Program Files/Git/etc/gitconfig\"\tx\n", "x", ConfigScope.System, "C:/Program Files/Git/etc/gitconfig")]
    [InlineData("command\tcommand line:\tFrom Command\n", "From Command", ConfigScope.Command, "command line:")]
    [InlineData("local\tfile:.git/config\tname\twith tab\n", "name\twith tab", ConfigScope.Local, ".git/config")]
    public void A_config_value_keeps_its_scope_and_file(string output, string value, ConfigScope scope, string file)
    {
        Assert.Equal(new ConfigValue(value, new ConfigOrigin(scope, file)), ConfigValue.Parse(output));
    }

    [Fact]
    public void Without_show_scope_the_origin_is_kept_and_the_scope_is_unknown()
    {
        Assert.Equal(new ConfigValue("octocat", new ConfigOrigin(ConfigScope.Unknown, ".git/config")), ConfigValue.Parse("file:.git/config\toctocat\n", withScope: false));
        Assert.Null(ConfigValue.Parse(""));
    }

    [Fact]
    public void Ssh_G_output_gives_the_host_port_user_and_every_key_file()
    {
        const string Output = "user git\r\nhostname ssh.github.com\r\nport 443\r\nidentitiesonly yes\r\n"
            + "identityfile ~/.ssh/id_ed25519_hubot\r\nidentityfile ~/.ssh/id with space\r\naddressfamily any\r\n";

        var resolution = SshResolution.Parse("github.com-hubot", Output)!;

        Assert.Equal(("github.com-hubot", "ssh.github.com", 443, "git", true), (resolution.HostAlias, resolution.HostName, resolution.Port, resolution.User, resolution.IdentitiesOnly));
        Assert.Equal(["~/.ssh/id_ed25519_hubot", "~/.ssh/id with space"], resolution.IdentityFiles);
        Assert.Null(SshResolution.Parse("x", "Bad configuration option: foo\n"));
    }

    [Theory]
    [InlineData("ssh -i ~/.ssh/key -o IdentitiesOnly=yes", new[] { "ssh", "-i", "~/.ssh/key", "-o", "IdentitiesOnly=yes" })]
    [InlineData("'C:/Program Files/OpenSSH/ssh.exe' -F \"C:/my config\"", new[] { "C:/Program Files/OpenSSH/ssh.exe", "-F", "C:/my config" })]
    [InlineData("ssh -o \"ProxyCommand=a \\\"b\\\"\"", new[] { "ssh", "-o", "ProxyCommand=a \"b\"" })]
    [InlineData("ssh a\\ b ''", new[] { "ssh", "a b", "" })]
    [InlineData("   ", new string[0])]
    public void An_ssh_command_splits_into_words_as_the_shell_does(string command, string[] words)
    {
        Assert.Equal(words, SshCommands.Split(command));
    }

    [Fact]
    public void Remote_v_gives_each_remote_its_first_push_url()
    {
        const string Output = "origin\tgit@github.com:o/r.git (fetch)\norigin\tgit@github.com-work:o/r.git (push)\n"
            + "origin\tgit@backup:o/r.git (push)\nazure\thttps://octocat@dev.azure.com/p/_git/r (fetch)\nazure\thttps://octocat@dev.azure.com/p/_git/r (push)\n";

        Assert.Equal([("origin", "git@github.com-work:o/r.git"), ("azure", "https://octocat@dev.azure.com/p/_git/r")], RemoteList.PushUrls(Output));
        Assert.Empty(RemoteList.PushUrls(""));
    }
}
