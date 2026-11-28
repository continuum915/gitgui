using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Clone and init against real Git, with a local repository as the source (no network).</summary>
public sealed class RepositoryCreateServiceTests : IDisposable
{
    private readonly GitRepositoryCreateService _service = new(new GitProcessRunner());
    private readonly string _parent = Path.Combine(Path.GetTempPath(), $"gitgui-create-{Guid.NewGuid():N}");

    public RepositoryCreateServiceTests() => Directory.CreateDirectory(_parent);

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_parent, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_parent, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    private string Target(string name = "ledger") => Path.Combine(_parent, name);

    private static string FileUrl(TempRepo repo) => new Uri(repo.Root).AbsoluteUri; // file:///C:/…, Git's network-style transport, which reports progress

    /// <summary>Collects reports on the reporting thread (Progress&lt;T&gt; would post them later).</summary>
    private sealed class Recorder(Action<GitProgress>? onReport = null) : IProgress<GitProgress>
    {
        public List<GitProgress> Reports { get; } = new();

        public void Report(GitProgress value)
        {
            lock (Reports)
            {
                Reports.Add(value);
            }

            onReport?.Invoke(value);
        }
    }

    private static async Task<TempRepo> SourceAsync(int files = 1)
    {
        var source = await TempRepo.CreateAsync(withInitialCommit: true);
        var random = new Random(7);
        for (var i = 0; i < files - 1; i++)
        {
            var bytes = new byte[8192];
            random.NextBytes(bytes);
            source.Write($"data/file{i}.txt", Convert.ToBase64String(bytes));
        }

        if (files > 1)
        {
            await source.GitAsync("add", "data");
            await source.GitAsync("commit", "-q", "-m", "data");
        }

        return source;
    }

    [Fact]
    public async Task A_clone_creates_a_working_copy_and_reports_progress()
    {
        using var source = await SourceAsync(files: 50);
        var progress = new Recorder();

        var result = await _service.CloneAsync(FileUrl(source), Target(), progress, source.Executable);

        Assert.Equal(Target(), result.Path);
        Assert.False(result.UsesSubmodules);
        Assert.True(File.Exists(Path.Combine(Target(), "README.md")));
        Assert.Contains(progress.Reports, report => report is { Phase: "Receiving objects", Percent: 100 });
    }

    [Fact]
    public async Task A_clone_says_when_the_repository_has_submodules()
    {
        using var source = await SourceAsync();
        source.Write(".gitmodules", "[submodule \"lib\"]\n\tpath = lib\n\turl = https://example.invalid/lib.git\n");
        await source.GitAsync("add", ".gitmodules");
        await source.GitAsync("commit", "-q", "-m", "submodules");

        var result = await _service.CloneAsync(source.Root, Target(), null, source.Executable);

        Assert.True(result.UsesSubmodules);
    }

    [Fact]
    public async Task Cancelling_mid_clone_removes_the_folder()
    {
        using var source = await SourceAsync(files: 2000);
        using var cancel = new CancellationTokenSource();
        var progress = new Recorder(_ => cancel.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _service.CloneAsync(FileUrl(source), Path.Combine(Target("deep"), "ledger"), progress, source.Executable, cancel.Token));

        Assert.NotEmpty(progress.Reports);
        Assert.False(Directory.Exists(Target("deep"))); // the missing parent it created goes too
    }

    [Fact]
    public async Task A_source_that_does_not_exist_fails_plainly_and_leaves_nothing()
    {
        using var git = await TempRepo.CreateAsync();
        var missing = Path.Combine(_parent, "no-such-repo");

        var error = await Assert.ThrowsAsync<GitCommandException>(() => _service.CloneAsync(missing, Target(), null, git.Executable));

        Assert.Equal($"{missing} was not found, or you do not have access to it.", error.Message);
        Assert.NotEmpty(error.Details);
        Assert.False(Directory.Exists(Target()));
    }

    [Fact]
    public async Task An_unreachable_host_names_the_host()
    {
        using var git = await TempRepo.CreateAsync();

        var error = await Assert.ThrowsAsync<GitCommandException>(() =>
            _service.CloneAsync("https://gitgui-no-such-host.invalid/acme/ledger.git", Target(), null, git.Executable));

        Assert.Contains("gitgui-no-such-host.invalid", error.Message);
        Assert.False(Directory.Exists(Target()));
    }

    [Fact]
    public async Task A_folder_that_is_not_empty_is_refused_before_git_runs()
    {
        using var source = await SourceAsync();
        Directory.CreateDirectory(Target());
        File.WriteAllText(Path.Combine(Target(), "notes.txt"), "mine");

        Assert.Equal(CreateTargetState.NotEmpty, _service.InspectTarget(_parent, "ledger").State);
        var error = await Assert.ThrowsAsync<GitCommandException>(() => _service.CloneAsync(source.Root, Target(), null, source.Executable));

        Assert.True(error.IsRefusal);
        Assert.Equal($"{Target()} already exists and is not empty.", error.Message);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Target(), "notes.txt")));
    }

    [Fact]
    public async Task An_empty_folder_that_existed_is_kept_after_a_failure()
    {
        using var git = await TempRepo.CreateAsync();
        Directory.CreateDirectory(Target());
        Assert.Equal(CreateTargetState.Empty, _service.InspectTarget(_parent, "ledger").State);

        await Assert.ThrowsAsync<GitCommandException>(() => _service.CloneAsync(Path.Combine(_parent, "missing"), Target(), null, git.Executable));

        Assert.True(Directory.Exists(Target()));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Target()));
    }

    [Fact]
    public async Task Init_creates_an_unborn_repository_on_the_chosen_branch()
    {
        using var git = await TempRepo.CreateAsync();

        await _service.InitAsync(Target(), "main", git.Executable);

        var head = await new GitProcessRunner().RunAsync(git.Executable.ExecutablePath, Target(), ["symbolic-ref", "HEAD"]);
        Assert.Equal("refs/heads/main", head.StandardOutput.Trim());
        var commits = await new GitProcessRunner().RunAsync(git.Executable.ExecutablePath, Target(), ["rev-parse", "--verify", "HEAD"]);
        Assert.NotEqual(0, commits.ExitCode); // no commits yet
    }

    [Fact]
    public async Task Init_on_an_older_git_sets_the_branch_with_symbolic_ref()
    {
        using var git = await TempRepo.CreateAsync();

        await _service.InitAsync(Target(), "trunk", git.Executable with { Version = "2.25.1" });

        var head = await new GitProcessRunner().RunAsync(git.Executable.ExecutablePath, Target(), ["symbolic-ref", "HEAD"]);
        Assert.Equal("refs/heads/trunk", head.StandardOutput.Trim());
    }

    [Theory]
    [InlineData("", "ledger", CreateTargetState.Invalid)]
    [InlineData("relative\\path", "ledger", CreateTargetState.Invalid)]
    [InlineData(null, "", CreateTargetState.Invalid)]
    [InlineData(null, "a|b", CreateTargetState.Invalid)]
    [InlineData(null, "new-folder", CreateTargetState.Missing)]
    public void Targets_are_inspected(string? location, string name, CreateTargetState expected)
    {
        Assert.Equal(expected, _service.InspectTarget(location ?? _parent, name).State);
    }

    [Theory]
    [InlineData(":")]
    [InlineData(":\\")]
    [InlineData(":/")]
    public void A_drive_letter_alone_means_the_root_of_that_drive(string suffix)
    {
        // "J:" on its own is Windows' "current folder on J", but in a Location box it means the drive's root.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var drive = Path.GetPathRoot(_parent)![0];
        var name = $"gitgui-missing-{Guid.NewGuid():N}";

        var target = _service.InspectTarget($"{drive}{suffix}", name);

        Assert.Equal(CreateTargetState.Missing, target.State);
        Assert.Equal($@"{drive}:\{name}", target.Path);
    }
}
