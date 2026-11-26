using System.Text;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Staging, unstaging and discarding selected lines of a hunk with real Git.</summary>
public sealed class HunkLineServiceTests : IDisposable
{
    private static readonly GitProcessRunner Runner = new();
    private static readonly string Original = Lines(1, 10);
    private readonly GitHunkService _service = new(Runner);
    private TempRepo? _repo;

    public void Dispose() => _repo?.Dispose();

    private static string Lines(params int[] range) =>
        string.Concat(Enumerable.Range(range[0], range[1] - range[0] + 1).Select(i => $"line {i}\n"));

    // One hunk: line 3 removed, line 4 changed, "a" and "b" added after line 6.
    private const string Changed = "line 1\nline 2\nLINE 4\nline 5\nline 6\na\nb\nline 7\nline 8\nline 9\nline 10\n";

    private async Task<HunkPatch.Hunk> OneHunkAsync(string after = Changed, string before = "", string path = "f.txt", bool staged = false)
    {
        _repo = await TempRepo.CreateAsync(withInitialCommit: true);
        WriteBytes(path, Encoding.UTF8.GetBytes(before.Length > 0 ? before : Original));
        await _repo.GitAsync("add", path);
        await _repo.GitAsync("commit", "-q", "-m", "base");
        WriteBytes(path, Encoding.UTF8.GetBytes(after));
        if (staged)
        {
            await _repo.GitAsync("add", path);
        }

        var diff = await Runner.RunBytesAsync(_repo.Executable.ExecutablePath, _repo.Root, staged ? ["diff", "--cached", "--", path] : ["diff", "--", path], null);
        return Assert.Single(HunkPatch.Parse(diff.Output).Hunks);
    }

    private static int[] Pick(HunkPatch.Hunk hunk, params string[] lines) =>
        lines.Select(line => hunk.Lines.ToList().IndexOf(line)).ToArray();

    private Task<HunkApplyResult> ApplyAsync(HunkAction action, HunkPatch.Hunk hunk, int[] selected, string path = "f.txt") =>
        _service.ApplyAsync(_repo!.Root, new GitHunkRequest(path, action, hunk.OldStart, hunk.Lines) { Selected = selected }, _repo.Executable);

    private async Task<string> IndexAsync(string path = "f.txt") => await _repo!.GitAsync("show", $":{path}");

    [Fact]
    public async Task Staging_one_added_line_puts_only_that_line_in_the_index()
    {
        var hunk = await OneHunkAsync();

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, hunk, Pick(hunk, "+a")));

        Assert.Equal(Lines(1, 6) + "a\n" + Lines(7, 10), await IndexAsync());
    }

    [Fact]
    public async Task Staging_only_a_removal_removes_just_that_line()
    {
        var hunk = await OneHunkAsync();

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, hunk, Pick(hunk, "-line 3")));

        Assert.Equal(Lines(1, 2) + Lines(4, 10), await IndexAsync());
    }

    [Fact]
    public async Task Staging_the_first_and_last_change_of_a_hunk()
    {
        var hunk = await OneHunkAsync();

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, hunk, Pick(hunk, "-line 3", "+b")));

        Assert.Equal(Lines(1, 2) + Lines(4, 6) + "b\n" + Lines(7, 10), await IndexAsync());
        Assert.Contains("+LINE 4", await _repo!.GitAsync("diff", "--", "f.txt"));
    }

    [Fact]
    public async Task Unstaging_one_added_line_keeps_the_rest_staged()
    {
        var hunk = await OneHunkAsync(staged: true);

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Unstage, hunk, Pick(hunk, "+a")));

        Assert.Equal("line 1\nline 2\nLINE 4\nline 5\nline 6\nb\nline 7\nline 8\nline 9\nline 10\n", await IndexAsync());
        Assert.Equal(Changed, _repo!.Read("f.txt"));
    }

    [Fact]
    public async Task Discarding_a_selected_removal_brings_back_only_that_line_on_disk()
    {
        var hunk = await OneHunkAsync();

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Discard, hunk, Pick(hunk, "-line 3")));

        Assert.Equal("line 1\nline 2\nline 3\nLINE 4\nline 5\nline 6\na\nb\nline 7\nline 8\nline 9\nline 10\n", _repo!.Read("f.txt"));
    }

    [Fact]
    public async Task Crlf_lines_are_staged_by_line_without_losing_their_cr()
    {
        var hunk = await OneHunkAsync("one\r\nTWO\r\nthree\r\nfour\r\n", "one\r\ntwo\r\nthree\r\n", "crlf.txt");

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, hunk, Pick(hunk, "+four"), "crlf.txt"));

        var index = await Runner.RunBytesAsync(_repo!.Executable.ExecutablePath, _repo.Root, ["show", ":crlf.txt"], null);
        Assert.Equal(Encoding.UTF8.GetBytes("one\r\ntwo\r\nthree\r\nfour\r\n"), index.Output);
    }

    [Fact]
    public async Task A_last_line_without_newline_is_staged_when_both_its_lines_are_picked()
    {
        var hunk = await OneHunkAsync("a\nb\nNEW", "a\nb\nold", "tail.txt");

        Assert.Equal(HunkApplyResult.Applied, await ApplyAsync(HunkAction.Stage, hunk, Pick(hunk, "-old", "+NEW"), "tail.txt"));

        Assert.Equal("a\nb\nNEW", await IndexAsync("tail.txt"));
    }

    [Fact]
    public async Task Picking_only_context_builds_no_patch()
    {
        var hunk = await OneHunkAsync();

        Assert.Equal(HunkApplyResult.NotFound, await ApplyAsync(HunkAction.Stage, hunk, Pick(hunk, " line 2")));
    }

    private void WriteBytes(string path, byte[] bytes) => File.WriteAllBytes(Path.Combine(_repo!.Root, path), bytes);
}
