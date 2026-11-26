using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary><c>GitConflictService</c> reads, writes and takes sides against real Git.</summary>
public sealed class ConflictServiceTests : IDisposable
{
    private const string File5 = "a\nb\nc\nd\ne\n";
    private static readonly GitProcessRunner Runner = new();
    private readonly GitConflictService _service = new(Runner);
    private readonly List<TempRepo> _repos = [];

    public void Dispose() => _repos.ForEach(repo => repo.Dispose());

    private async Task<TempRepo> RepoAsync()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        return repo;
    }

    private static async Task CommitAsync(TempRepo repo, string path, string content, string message)
    {
        repo.Write(path, content);
        await repo.GitAsync("add", "--", path);
        await repo.GitAsync("commit", "-q", "-m", message);
    }

    /// <summary>main and feature both change lines 2 and 5 of f.txt; main is checked out.</summary>
    private async Task<TempRepo> DivergedAsync(string? baseContent = File5)
    {
        var repo = await RepoAsync();
        if (baseContent is not null)
        {
            await CommitAsync(repo, "f.txt", baseContent, "base");
        }

        await repo.GitAsync("switch", "-q", "-c", "feature");
        await CommitAsync(repo, "f.txt", "a\nB-feat\nc\nd\nE-feat\n", "feature");
        await repo.GitAsync("switch", "-q", "main");
        await CommitAsync(repo, "f.txt", "a\nB-main\nc\nd\nE-main\n", "main");
        return repo;
    }

    private async Task<TempRepo> MergedAsync(params string[] config)
    {
        var repo = await DivergedAsync();
        await repo.TryGitAsync([.. config, "merge", "feature"]);
        return repo;
    }

    private Task<ConflictFile> ReadAsync(TempRepo repo, string path = "f.txt") => _service.ReadAsync(repo.Root, path, repo.Executable);

    private static ConflictRegion Region(ConflictFile file, int index) => file.Document!.Regions.ElementAt(index - 1);

    [Fact]
    public async Task A_merge_conflict_reads_as_two_regions_with_their_base()
    {
        var repo = await MergedAsync();

        var file = await ReadAsync(repo);

        Assert.Equal(ConflictFileKind.Text, file.Kind);
        Assert.Equal(2, file.Document!.RegionCount);
        Assert.Equal(["B-main"], Region(file, 1).Ours);
        Assert.Equal(["b"], Region(file, 1).Base);
        Assert.Equal(["B-feat"], Region(file, 1).Theirs);
        Assert.Equal(["E-feat"], Region(file, 2).Theirs);
        Assert.False(file.Working.EditedSinceConflict);
        Assert.Equal(ConflictEncoding.Utf8, file.Working.Encoding);
        Assert.Equal(GitConflictService.Hash(File.ReadAllBytes(Path.Combine(repo.Root, "f.txt"))), file.Working.Hash);
    }

    [Fact]
    public async Task The_users_conflict_style_does_not_change_the_regions()
    {
        var repo = await MergedAsync("-c", "merge.conflictStyle=zdiff3");

        var file = await ReadAsync(repo);

        Assert.Equal(ConflictFileKind.Text, file.Kind);
        Assert.Equal(2, file.Document!.RegionCount);
        Assert.False(file.Working.EditedSinceConflict);
    }

    [Fact]
    public async Task An_add_add_conflict_merges_against_an_empty_base()
    {
        var repo = await DivergedAsync(baseContent: null);
        await repo.TryGitAsync("merge", "feature");

        var file = await ReadAsync(repo);

        Assert.Equal(ConflictFileKind.Text, file.Kind);
        var region = Assert.Single(file.Document!.Regions);
        Assert.Empty(region.Base);
    }

    [Fact]
    public async Task During_a_rebase_the_current_side_is_the_branch_being_rebased_onto()
    {
        var repo = await DivergedAsync();
        await repo.GitAsync("switch", "-q", "feature");
        await repo.TryGitAsync("rebase", "main");

        var file = await ReadAsync(repo);

        Assert.Equal(["B-main"], Region(file, 1).Ours);
        Assert.Equal(["B-feat"], Region(file, 1).Theirs);
    }

    [Fact]
    public async Task Cherry_pick_revert_and_stash_pop_conflicts_are_text_conflicts()
    {
        var picked = await DivergedAsync();
        await picked.TryGitAsync("cherry-pick", "feature");
        Assert.Equal(ConflictFileKind.Text, (await ReadAsync(picked)).Kind);

        var reverted = await DivergedAsync();
        await CommitAsync(reverted, "f.txt", "a\nB-later\nc\nd\nE-later\n", "later");
        await reverted.TryGitAsync("revert", "--no-edit", "HEAD~1");
        Assert.Equal(ConflictFileKind.Text, (await ReadAsync(reverted)).Kind);

        var stashed = await DivergedAsync();
        stashed.Write("f.txt", "a\nB-stash\nc\nd\nE-stash\n");
        await stashed.GitAsync("stash", "push", "-q");
        await CommitAsync(stashed, "f.txt", "a\nB-new\nc\nd\nE-new\n", "new");
        await stashed.TryGitAsync("stash", "pop");
        var stash = await ReadAsync(stashed);
        Assert.Equal(ConflictFileKind.Text, stash.Kind);
        Assert.Equal(["B-stash"], Region(stash, 1).Theirs);
    }

    [Fact]
    public async Task A_binary_conflict_is_not_editable_as_text()
    {
        var repo = await RepoAsync();
        await repo.GitAsync("switch", "-q", "-c", "feature");
        File.WriteAllBytes(Path.Combine(repo.Root, "b.bin"), [0, 1, 2]);
        await repo.GitAsync("add", "b.bin");
        await repo.GitAsync("commit", "-q", "-m", "feature bin");
        await repo.GitAsync("switch", "-q", "main");
        File.WriteAllBytes(Path.Combine(repo.Root, "b.bin"), [0, 9, 9]);
        await repo.GitAsync("add", "b.bin");
        await repo.GitAsync("commit", "-q", "-m", "main bin");
        await repo.TryGitAsync("merge", "feature");

        Assert.Equal(ConflictFileKind.Binary, (await ReadAsync(repo, "b.bin")).Kind);
    }

    [Fact]
    public async Task Crlf_working_files_keep_their_line_ending()
    {
        var repo = await DivergedAsync();
        await repo.GitAsync("config", "core.autocrlf", "true");
        await repo.TryGitAsync("merge", "feature");

        var file = await ReadAsync(repo);

        Assert.Equal("\r\n", file.Working.LineEnding);
        Assert.False(file.Working.EditedSinceConflict);
    }

    [Fact]
    public async Task A_filter_attribute_sends_the_file_to_the_fallback()
    {
        var repo = await MergedAsync();
        repo.Write(".gitattributes", "f.txt filter=lfs\n");

        Assert.Equal(ConflictFileKind.Filtered, (await ReadAsync(repo)).Kind);
    }

    [Fact]
    public async Task Edits_after_the_conflict_and_removed_markers_are_detected()
    {
        var repo = await MergedAsync();
        repo.Write("f.txt", repo.Read("f.txt").Replace("a\n", "A edited\n", StringComparison.Ordinal));

        Assert.True((await ReadAsync(repo)).Working.EditedSinceConflict);

        repo.Write("f.txt", "a\nresolved by hand\n");
        Assert.Equal(ConflictFileKind.NoMarkers, (await ReadAsync(repo)).Kind);
    }

    [Fact]
    public async Task A_write_is_refused_when_the_file_changed_and_done_when_overwriting()
    {
        var repo = await MergedAsync();
        var file = await ReadAsync(repo);
        var text = ConflictMerge.Build(file.Document!, ["B-main", "E-feat"], file.Working.LineEnding);
        repo.Write("f.txt", "someone else\n");

        Assert.Equal(ConflictWriteResult.ChangedOnDisk, await _service.WriteAsync(repo.Root, "f.txt", text, file.Working.Encoding, file.Working.Hash, overwrite: false));
        Assert.Equal("someone else\n", repo.Read("f.txt"));

        Assert.Equal(ConflictWriteResult.Written, await _service.WriteAsync(repo.Root, "f.txt", text, file.Working.Encoding, file.Working.Hash, overwrite: true));
        Assert.Equal("a\nB-main\nc\nd\nE-feat\n", repo.Read("f.txt"));
        Assert.Empty(Directory.GetFiles(repo.Root, "*.tmp"));
    }

    [Fact]
    public async Task A_partial_save_is_read_back_with_its_settled_region()
    {
        var repo = await MergedAsync();
        var file = await ReadAsync(repo);
        var text = ConflictMerge.BuildPartial(file.Document!, ["B-main", null], new ConflictMarkerLabels("CURRENT", "BASE", "INCOMING"), file.Working.LineEnding);
        await _service.WriteAsync(repo.Root, "f.txt", text, file.Working.Encoding, file.Working.Hash, overwrite: false);

        var again = await ReadAsync(repo);

        Assert.Equal(ConflictFileKind.Text, again.Kind);
        Assert.False(again.Working.EditedSinceConflict);
        Assert.Equal(["B-main", null], again.Working.Saved);
        Assert.NotEqual(file.Working.Hash, again.Working.Hash);
    }

    [Fact]
    public async Task Taking_a_side_replaces_the_working_file_with_that_version()
    {
        var repo = await MergedAsync();

        await _service.TakeSideAsync(repo.Root, "f.txt", ConflictSide.Theirs, repo.Executable);

        Assert.Equal("a\nB-feat\nc\nd\nE-feat\n", repo.Read("f.txt"));
    }

    [Fact]
    public async Task A_path_that_is_not_conflicted_or_old_git_is_not_editable()
    {
        var repo = await MergedAsync();

        Assert.Equal(ConflictFileKind.NotEditable, (await ReadAsync(repo, "README.md")).Kind);
        var old = await _service.ReadAsync(repo.Root, "f.txt", repo.Executable with { Version = "2.42.0" });
        Assert.Equal(ConflictFileKind.OldGit, old.Kind);
    }
}
