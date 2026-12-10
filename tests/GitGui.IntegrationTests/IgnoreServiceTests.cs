using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>
/// Writing ignore patterns with real Git. Git runs with a temporary HOME, XDG_CONFIG_HOME and global config, so the
/// machine's own global ignore file and config are never read or written.
/// </summary>
public sealed class IgnoreServiceTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), $"gitgui-home-{Guid.NewGuid():N}");

    public IgnoreServiceTests()
    {
        Directory.CreateDirectory(_home);
        File.WriteAllText(GlobalConfig, "");
    }

    private string GlobalConfig => Path.Combine(_home, ".gitconfig");

    private string Xdg => Path.Combine(_home, "xdg");

    private Dictionary<string, string> Environment(bool xdg = true) => new()
    {
        ["HOME"] = _home,
        ["USERPROFILE"] = _home,
        ["XDG_CONFIG_HOME"] = xdg ? Xdg : "",
        ["GIT_CONFIG_GLOBAL"] = GlobalConfig,
        ["GIT_CONFIG_NOSYSTEM"] = "1",
    };

    private GitIgnoreService Service(bool xdg = true) => new(new GitProcessRunner(), new IdentityEnvironment(Environment(xdg)));

    // Untracked files as Git lists them under the same environment (so the global ignore file is the temporary one).
    private async Task<string[]> UntrackedAsync(TempRepo repo, bool xdg = true)
    {
        var result = await new GitProcessRunner().RunWithEnvironmentAsync(repo.Executable.ExecutablePath, repo.Root, ["status", "--porcelain", "--untracked-files=all"], Environment(xdg));
        result.EnsureSuccess("git status failed");
        return [.. result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => line.StartsWith("?? ", StringComparison.Ordinal)).Select(line => line[3..].Trim())];
    }

    [Fact]
    public async Task A_gitignore_pattern_hides_the_file_and_the_gitignore_itself_shows_up()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("logs/a[1].log", "x");
        repo.Write("logs/b.log", "x");

        var added = await Service().AppendAsync(repo.Root, IgnoreDestination.Repository, [IgnorePattern.ForFile("logs/a[1].log")], repo.Executable);

        Assert.Equal(1, added);
        Assert.Equal(["logs/b.log", ".gitignore"], (await UntrackedAsync(repo)).Order().Reverse());
        Assert.Equal("/logs/a\\[1].log\n", repo.Read(".gitignore"));
    }

    [Fact]
    public async Task The_clone_exclude_file_hides_the_file_and_keeps_the_crlf_lines_it_had()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write(".git/info/exclude", "# git ls-files --others --exclude-from=.git/info/exclude\r\n*.tmp");
        repo.Write("notes.txt", "x");

        Assert.Equal(1, await Service().AppendAsync(repo.Root, IgnoreDestination.Clone, ["/notes.txt", "*.tmp"], repo.Executable));

        Assert.Empty(await UntrackedAsync(repo));
        Assert.Equal("# git ls-files --others --exclude-from=.git/info/exclude\r\n*.tmp\r\n/notes.txt\r\n", repo.Read(".git/info/exclude"));
    }

    [Fact]
    public async Task A_linked_worktree_writes_the_main_repositorys_exclude_file()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var linked = Path.Combine(Path.GetTempPath(), $"gitgui-wt-{Guid.NewGuid():N}");
        await repo.GitAsync("worktree", "add", "-q", "-b", "side", linked);
        try
        {
            var path = await Service().LocateAsync(linked, IgnoreDestination.Clone, repo.Executable);

            Assert.Equal(Path.GetFullPath(Path.Combine(repo.Root, ".git", "info", "exclude")), path);
        }
        finally
        {
            await repo.GitAsync("worktree", "remove", "--force", linked);
        }
    }

    [Fact]
    public async Task The_global_file_is_git_defaults_one_under_xdg_or_home_and_is_created_with_its_folder()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("a.swp", "x");

        Assert.Equal(Path.Combine(Xdg, "git", "ignore"), await Service().LocateAsync(repo.Root, IgnoreDestination.Global, repo.Executable));
        Assert.Equal(Path.Combine(_home, ".config", "git", "ignore"), await Service(xdg: false).LocateAsync(repo.Root, IgnoreDestination.Global, repo.Executable));

        Assert.Equal(1, await Service().AppendAsync(repo.Root, IgnoreDestination.Global, ["*.swp"], repo.Executable));
        Assert.Empty(await UntrackedAsync(repo));
        Assert.Equal("*.swp\n", File.ReadAllText(Path.Combine(Xdg, "git", "ignore")));
        Assert.Equal("", File.ReadAllText(GlobalConfig)); // Git's config is never changed
    }

    [Fact]
    public async Task A_configured_core_excludes_file_is_used_with_its_tilde_expanded()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        File.WriteAllText(GlobalConfig, "[core]\n\texcludesFile = ~/my-ignores\n");
        repo.Write("a.bak", "x");

        Assert.Equal(Path.GetFullPath(Path.Combine(_home, "my-ignores")), Path.GetFullPath(await Service().LocateAsync(repo.Root, IgnoreDestination.Global, repo.Executable)));

        await Service().AppendAsync(repo.Root, IgnoreDestination.Global, ["*.bak"], repo.Executable);
        Assert.Empty(await UntrackedAsync(repo));
        Assert.Equal(0, await Service().AppendAsync(repo.Root, IgnoreDestination.Global, ["*.bak"], repo.Executable));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_home, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
