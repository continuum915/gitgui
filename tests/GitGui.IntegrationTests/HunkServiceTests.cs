using System.Text;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>One hunk staged, unstaged or discarded through <c>git apply</c>, byte for byte.</summary>
public sealed class HunkServiceTests : IDisposable
{
    private static readonly GitProcessRunner Runner = new();
    private readonly GitHunkService _service = new(Runner);
    private TempRepo? _repo;

    public void Dispose() => _repo?.Dispose();

    private static string Numbered(int count, Func<int, string>? change = null) =>
        string.Concat(Enumerable.Range(1, count).Select(i => (change?.Invoke(i) ?? $"line {i}") + "\n"));

    // 30 lines, committed; then lines 2, 15 and 28 change, giving three hunks.
    private async Task<TempRepo> ThreeHunksAsync()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repo.Write("f.txt", Numbered(30));
        await _repo.GitAsync("add", "f.txt");
        await _repo.GitAsync("commit", "-q", "-m", "thirty lines");
        _repo.Write("f.txt", Numbered(30, i => i is 2 or 15 or 28 ? $"line {i} changed" : null!));
        return _repo;
    }

    private async Task<IReadOnlyList<HunkPatch.Hunk>> HunksAsync(bool staged = false)
    {
        var arguments = staged ? new[] { "diff", "--cached", "--", "f.txt" } : ["diff", "--", "f.txt"];
        var diff = await Runner.RunBytesAsync(_repo!.Executable.ExecutablePath, _repo.Root, arguments, null);
        return HunkPatch.Parse(diff.Output).Hunks;
    }

    private Task<HunkApplyResult> ApplyAsync(HunkAction action, HunkPatch.Hunk hunk, string path = "f.txt") =>
        _service.ApplyAsync(_repo!.Root, new GitHunkRequest(path, action, hunk.OldStart, hunk.Lines), _repo.Executable);

    private async Task<byte[]> IndexBytesAsync(string path)
    {
        var shown = await Runner.RunBytesAsync(_repo!.Executable.ExecutablePath, _repo.Root, ["show", $":{path}"], null);
        shown.EnsureSuccess("show failed");
        return shown.Output;
    }

    private async Task<string> StagedDiffAsync() => await _repo!.GitAsync("diff", "--cached", "--", "f.txt");

    [Fact]
    public async Task Staging_the_second_of_three_hunks_puts_only_that_change_in_the_index()
    {
        await ThreeHunksAsync();
        var hunks = await HunksAsync();
        Assert.Equal(3, hunks.Count);

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, hunks[1]));

        Assert.Equal(Numbered(30, i => i == 15 ? "line 15 changed" : null!), Encoding.UTF8.GetString(await IndexBytesAsync("f.txt")));
        Assert.Equal(2, (await HunksAsync()).Count);
    }

    [Fact]
    public async Task Unstaging_one_hunk_leaves_the_others_staged()
    {
        var repo = await ThreeHunksAsync();
        await repo.GitAsync("add", "f.txt");

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Unstage, (await HunksAsync(staged: true))[0]));

        var staged = await StagedDiffAsync();
        Assert.DoesNotContain("+line 2 changed", staged);
        Assert.Contains("+line 15 changed", staged);
        Assert.Contains("+line 28 changed", staged);
        Assert.Contains("line 2 changed", repo.Read("f.txt"));
    }

    [Fact]
    public async Task A_hunk_is_found_by_its_lines_after_an_earlier_one_shifted_the_line_numbers()
    {
        var repo = await ThreeHunksAsync();
        repo.Write("f.txt", Numbered(30, i => i switch { 2 => "line 2\nnew a\nnew b\nnew c", 28 => "line 28 changed", _ => null! }));
        var original = await HunksAsync();
        await ApplyAsync(HunkAction.Stage, original[0]);

        // The working-tree diff's second hunk now starts 3 lines lower than in the diff the request came from.
        Assert.NotEqual(original[1].OldStart, (await HunksAsync())[0].OldStart);
        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, original[1]));

        Assert.Empty(await HunksAsync());
    }

    [Fact]
    public async Task Crlf_lines_stay_crlf_in_the_index()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        WriteBytes("crlf.txt", Encoding.UTF8.GetBytes("one\r\ntwo\r\nthree\r\n"));
        await _repo.GitAsync("add", "crlf.txt");
        await _repo.GitAsync("commit", "-q", "-m", "crlf");
        var changed = Encoding.UTF8.GetBytes("one\r\nTWO\r\nthree\r\n");
        WriteBytes("crlf.txt", changed);

        var hunk = Assert.Single(await HunksOfAsync("crlf.txt"));
        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, hunk, "crlf.txt"));

        Assert.Equal(changed, await IndexBytesAsync("crlf.txt"));
    }

    [Fact]
    public async Task A_missing_final_newline_is_staged_exactly()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repo.Write("tail.txt", "a\nb\nlast");
        await _repo.GitAsync("add", "tail.txt");
        await _repo.GitAsync("commit", "-q", "-m", "tail");
        _repo.Write("tail.txt", "a\nb\nlast changed");

        var hunk = Assert.Single(await HunksOfAsync("tail.txt"));
        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, hunk, "tail.txt"));

        Assert.Equal("a\nb\nlast changed", Encoding.UTF8.GetString(await IndexBytesAsync("tail.txt")));
    }

    [Fact]
    public async Task A_latin1_file_is_staged_byte_for_byte_from_the_lines_the_diff_view_shows()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var latin1 = Encoding.Latin1;
        WriteBytes("caf.txt", latin1.GetBytes("café\nnaïve\n"));
        await _repo.GitAsync("add", "caf.txt");
        await _repo.GitAsync("commit", "-q", "-m", "latin1");
        var changed = latin1.GetBytes("café crème\nnaïve\n");
        WriteBytes("caf.txt", changed);

        // The diff view decodes Git's output as UTF-8, so these lines hold replacement characters.
        var stack = new RealStack();
        await stack.OpenAsync(_repo.Root);
        var text = (await stack.DiffAsync("caf.txt", GitDiffSide.WorkingTree)).Text;
        var shown = text.Split('\n').SkipWhile(line => !line.StartsWith("@@", StringComparison.Ordinal)).Skip(1).Where(line => line.Length > 0).ToArray();
        Assert.Contains(shown, line => line.Contains('�'));

        var result = await _service.ApplyAsync(_repo.Root, new GitHunkRequest("caf.txt", HunkAction.Stage, 1, shown), _repo.Executable);

        Assert.Equal(HunkApplyResult.Applied, result);
        Assert.Equal(changed, await IndexBytesAsync("caf.txt"));
    }

    [Fact]
    public async Task A_hunk_that_changed_since_it_was_shown_is_not_found_and_nothing_is_applied()
    {
        var repo = await ThreeHunksAsync();
        var shown = (await HunksAsync())[1];
        repo.Write("f.txt", Numbered(30, i => i == 15 ? "line 15 changed again" : null!));

        Assert.Equal(HunkApplyResult.NotFound, await ApplyAsync(HunkAction.Stage, shown));
        Assert.Empty(await StagedDiffAsync());
    }

    [Fact]
    public async Task A_hunk_of_a_file_with_no_changes_left_is_not_found()
    {
        var repo = await ThreeHunksAsync();
        var shown = (await HunksAsync())[0];
        await repo.GitAsync("checkout", "--", "f.txt");

        Assert.Equal(HunkApplyResult.NotFound, await ApplyAsync(HunkAction.Stage, shown));
    }

    [Fact]
    public async Task A_new_file_cannot_be_unstaged_hunk_by_hunk()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repo.Write("f.txt", "new\n");
        await _repo.GitAsync("add", "f.txt");

        var hunk = Assert.Single(await HunksAsync(staged: true));

        Assert.Equal(HunkApplyResult.Unsupported, await ApplyAsync(HunkAction.Unstage, hunk));
        Assert.Contains("+new", await StagedDiffAsync());
    }

    [Fact]
    public async Task Discarding_a_hunk_reverses_it_on_disk_and_keeps_the_others()
    {
        var repo = await ThreeHunksAsync();

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Discard, (await HunksAsync())[2]));

        Assert.Equal(Numbered(30, i => i is 2 or 15 ? $"line {i} changed" : null!), repo.Read("f.txt"));
        Assert.Empty(await StagedDiffAsync());
    }

    [Fact]
    public async Task Discarding_a_hunk_through_the_workflow_backs_up_first_and_the_backup_brings_it_back()
    {
        var repo = await ThreeHunksAsync();
        var stack = new RealStack();
        var snapshot = await stack.OpenAsync(repo.Root);
        var hunk = (await HunksAsync())[1];

        var outcome = await stack.Hunks.ApplyAsync(new GitGui.Application.Changes.HunkRequest(
            snapshot.Session.Id, snapshot.Revision, new GitHunkRequest("f.txt", HunkAction.Discard, hunk.OldStart, hunk.Lines)));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.StartsWith("Discarded a hunk of f.txt. To get it back: git stash apply ", outcome.Message, StringComparison.Ordinal);
        Assert.Equal(Numbered(30, i => i is 2 or 28 ? $"line {i} changed" : null!), repo.Read("f.txt"));

        var backup = outcome.Message[(outcome.Message.LastIndexOf(' ') + 1)..];
        await repo.GitAsync("checkout", "--", "f.txt");
        await repo.GitAsync("stash", "apply", backup);
        Assert.Contains("line 15 changed", repo.Read("f.txt"));
    }

    [Fact]
    public async Task Discarding_a_hunk_keeps_crlf_on_disk_with_autocrlf()
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await _repo.GitAsync("config", "core.autocrlf", "true");
        WriteBytes("win.txt", Encoding.UTF8.GetBytes("one\r\ntwo\r\nthree\r\n"));
        await _repo.GitAsync("add", "win.txt");
        await _repo.GitAsync("commit", "-q", "-m", "crlf in the work tree, lf in the repository");
        WriteBytes("win.txt", Encoding.UTF8.GetBytes("one\r\nTWO\r\nthree\r\n"));

        var hunk = Assert.Single(await HunksOfAsync("win.txt"));
        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Discard, hunk, "win.txt"));

        Assert.Equal(Encoding.UTF8.GetBytes("one\r\ntwo\r\nthree\r\n"), await File.ReadAllBytesAsync(Path.Combine(_repo.Root, "win.txt")));
    }

    private async Task<IReadOnlyList<HunkPatch.Hunk>> HunksOfAsync(string path)
    {
        var diff = await Runner.RunBytesAsync(_repo!.Executable.ExecutablePath, _repo.Root, ["diff", "--", path], null);
        return HunkPatch.Parse(diff.Output).Hunks;
    }

    private void WriteBytes(string path, byte[] bytes) => File.WriteAllBytes(Path.Combine(_repo!.Root, path), bytes);
}
