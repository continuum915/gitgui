using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.Infrastructure.Platform;

namespace GitGui.UnitTests;

public sealed class PersistenceAndParsingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"gitgui-persist-{Guid.NewGuid():N}");

    public PersistenceAndParsingTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("")]
    [InlineData("[1, 2, 3]")]
    public async Task A_malformed_state_file_does_not_stop_startup_and_is_set_aside(string content)
    {
        var path = Path.Combine(_directory, "state.json");
        await File.WriteAllTextAsync(path, content);

        var state = await new JsonAppStateStore(path).LoadAsync();

        Assert.Null(state.CurrentRepositoryPath);
        Assert.Empty(state.RecentRepositoryPaths);
        Assert.True(File.Exists(path + ".corrupt"));
    }

    [Fact]
    public async Task A_state_file_missing_the_recents_list_loads_with_an_empty_list()
    {
        var path = Path.Combine(_directory, "state.json");
        await File.WriteAllTextAsync(path, "{ \"currentRepositoryPath\": \"C:/repos/x\" }");

        var state = await new JsonAppStateStore(path).LoadAsync();

        Assert.Equal("C:/repos/x", state.CurrentRepositoryPath);
        Assert.Empty(state.RecentRepositoryPaths);
    }

    [Fact]
    public async Task Saving_replaces_the_file_atomically_and_leaves_no_temporary_files()
    {
        var path = Path.Combine(_directory, "state.json");
        var store = new JsonAppStateStore(path);

        await store.SaveAsync(new AppState("one", ["one"]));
        await store.SaveAsync(new AppState("two", ["two", "one"]));

        Assert.Equal("two", (await store.LoadAsync()).CurrentRepositoryPath);
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task A_failed_save_leaves_the_previous_file_untouched()
    {
        var path = Path.Combine(_directory, "state.json");
        var store = new JsonAppStateStore(path);
        await store.SaveAsync(new AppState("keep", ["keep"]));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(new AppState("lose", ["lose"]), cancelled.Token));

        Assert.Equal("keep", (await store.LoadAsync()).CurrentRepositoryPath);
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Drafts_round_trip_per_repository_and_empty_drafts_are_removed()
    {
        var store = new JsonCommitDraftStore(Path.Combine(_directory, "drafts.json"));

        await store.SaveAsync(@"C:\repos\a", new CommitDraft("A summary", "A body"));
        await store.SaveAsync(@"C:\repos\b", new CommitDraft("B summary", ""));

        Assert.Equal(new CommitDraft("A summary", "A body"), await store.LoadAsync(@"C:\repos\a"));
        Assert.Equal("B summary", (await store.LoadAsync(@"C:\repos\b")).Summary);
        Assert.True((await store.LoadAsync(@"C:\repos\none")).IsEmpty);

        await store.SaveAsync(@"C:\repos\a", CommitDraft.Empty);
        Assert.True((await store.LoadAsync(@"C:\repos\a")).IsEmpty);
        Assert.Equal("B summary", (await store.LoadAsync(@"C:\repos\b")).Summary);
    }

    [Fact]
    public async Task A_corrupt_draft_file_loads_as_no_drafts_and_can_be_written_again()
    {
        var path = Path.Combine(_directory, "drafts.json");
        await File.WriteAllTextAsync(path, "garbage");
        var store = new JsonCommitDraftStore(path);

        Assert.True((await store.LoadAsync(@"C:\repos\a")).IsEmpty);
        await store.SaveAsync(@"C:\repos\a", new CommitDraft("fresh", ""));

        Assert.Equal("fresh", (await store.LoadAsync(@"C:\repos\a")).Summary);
    }

    [Fact]
    public async Task Concurrent_draft_saves_do_not_lose_each_other()
    {
        var store = new JsonCommitDraftStore(Path.Combine(_directory, "drafts.json"));

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => store.SaveAsync($@"C:\repos\r{i}", new CommitDraft($"s{i}", ""))));

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal($"s{i}", (await store.LoadAsync($@"C:\repos\r{i}")).Summary);
        }
    }

    // --- parsing and diagnostics ---

    [Fact]
    public void An_unborn_branch_is_reported_from_the_initial_object_id()
    {
        var status = new GitStatusParser().Parse("# branch.oid (initial)\0# branch.head main\0? file.txt\0");

        Assert.True(status.Branch.IsUnborn);
        Assert.Null(status.Branch.HeadId);
        Assert.Equal("main", status.Branch.Head);
        Assert.Single(status.Files);
    }

    [Fact]
    public void A_branch_with_commits_is_not_unborn_and_detached_head_is_kept_verbatim()
    {
        var status = new GitStatusParser().Parse("# branch.oid 0123456789abcdef\0# branch.head (detached)\0");

        Assert.False(status.Branch.IsUnborn);
        Assert.Equal("(detached)", status.Branch.Head);
        Assert.Equal("0123456789abcdef", status.Branch.HeadId);
    }

    [Fact]
    public void Renames_keep_their_original_path_and_names_with_spaces_survive()
    {
        var payload =
            "2 R. N... 100644 100644 100644 aaaaaaa bbbbbbb R100 new name.txt\0old name.txt\0" +
            "1 .M N... 100644 100644 100644 aaaaaaa bbbbbbb dir/with space.txt\0";

        var status = new GitStatusParser().Parse(payload);

        Assert.Equal("new name.txt", status.Files[0].Path);
        Assert.Equal("old name.txt", status.Files[0].OriginalPath);
        Assert.Equal("dir/with space.txt", status.Files[1].Path);
        Assert.True(status.Files[1].HasWorkingTreeChange && !status.Files[1].HasStagedChange);
    }

    [Fact]
    public void Status_content_comparison_looks_at_values_not_list_references()
    {
        var file = new GitFileStatus("a.txt", null, GitFileState.Unmodified, GitFileState.Modified, false);
        var first = new GitRepositoryStatus(new GitRepositoryBranchStatus("main", null, 0, 0), [file], false);
        var same = new GitRepositoryStatus(new GitRepositoryBranchStatus("main", null, 0, 0), [file with { }], false);
        var different = first with { Files = [file with { WorkTreeState = GitFileState.Deleted }] };

        Assert.True(first.SameContentAs(same));
        Assert.False(first.SameContentAs(different));
        Assert.False(first.SameContentAs(first with { InProgressOperation = GitOperationKind.Merge }));
    }

    [Theory]
    [InlineData("fatal: unable to access 'https://user:s3cret@example.com/repo.git/'", "https://***@example.com")]
    [InlineData("ssh://deploy:hunter2@host/path", "ssh://***@host/path")]
    [InlineData("nothing sensitive here", "nothing sensitive here")]
    public void Credentials_embedded_in_urls_are_removed_from_diagnostics(string raw, string expectedFragment)
    {
        var cleaned = GitDiagnostics.Sanitize(raw);

        Assert.Contains(expectedFragment, cleaned);
        Assert.DoesNotContain("s3cret", cleaned);
        Assert.DoesNotContain("hunter2", cleaned);
    }

    [Fact]
    public void Command_exceptions_expose_exit_code_and_sanitized_details_without_bloating_the_message()
    {
        var result = new GitCommandResult(128, "out line", "fatal: https://a:b@host/x failed");

        var exception = Assert.Throws<GitCommandException>(() => result.EnsureSuccess("Unable to fetch."));

        Assert.Equal("Unable to fetch.", exception.Message);
        Assert.Equal(128, exception.ExitCode);
        Assert.Contains("failed", exception.Details);
        Assert.Contains("out line", exception.Details);
        Assert.DoesNotContain("a:b", exception.Details);
    }
}
