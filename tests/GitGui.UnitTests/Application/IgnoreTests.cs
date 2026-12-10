using GitGui.Application.Changes;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>Ignore patterns, appending them to an ignore file's text, and the workflow that writes them.</summary>
public sealed class IgnoreTests
{
    private readonly Harness _h = new();

    private static GitFileStatus Untracked(string path) => Harness.File(path, GitFileState.Untracked, GitFileState.Untracked);

    [Theory]
    [InlineData("a.log", "/a.log")]
    [InlineData("src/tmp/a.log", "/src/tmp/a.log")]
    [InlineData("#notes.txt", "/#notes.txt")] // anchored: not a comment
    [InlineData("!important", "/!important")] // anchored: not a negation
    [InlineData("a[1].txt", "/a\\[1].txt")]
    [InlineData("a*b?.txt", "/a\\*b\\?.txt")]
    [InlineData("back\\slash", "/back\\\\slash")]
    [InlineData("trailing  ", "/trailing\\ \\ ")]
    [InlineData("in side.txt", "/in side.txt")]
    public void A_file_pattern_matches_exactly_that_path(string path, string pattern) =>
        Assert.Equal(pattern, IgnorePattern.ForFile(path));

    [Theory]
    [InlineData("src/tmp/a.log", "*.log")]
    [InlineData("archive.tar.gz", "*.gz")]
    [InlineData("a.[x]", "*.\\[x]")]
    [InlineData(".env", null)]
    [InlineData("Makefile", null)]
    [InlineData("dir.d/Makefile", null)]
    [InlineData("name.", null)]
    public void An_extension_pattern_needs_a_name_before_the_dot(string path, string? pattern) =>
        Assert.Equal(pattern, IgnorePattern.ForExtension(path));

    [Fact]
    public void Folder_patterns_are_anchored_and_end_with_a_slash()
    {
        Assert.Equal("/src/tmp/", IgnorePattern.ForFolder("src/tmp"));
        Assert.Equal("/src/tmp/", IgnorePattern.ForFolder("src/tmp/"));
        Assert.Equal("src/tmp", IgnorePattern.FolderOf("src/tmp/a.log"));
        Assert.Null(IgnorePattern.FolderOf("a.log"));
        Assert.False(IgnorePattern.CanWrite("a\nb"));
        Assert.True(IgnorePattern.CanWrite("a b"));
    }

    [Theory]
    [InlineData("", "/a\n", 1)]
    [InlineData("bin/\n", "bin/\n/a\n", 1)]
    [InlineData("bin/", "bin/\n/a\n", 1)] // a missing final newline comes first
    [InlineData("bin/\r\nobj/\r\n", "bin/\r\nobj/\r\n/a\r\n", 1)] // the file's own line endings
    [InlineData("/a\n", "/a\n", 0)]
    [InlineData("x\r\n/a\r\n", "x\r\n/a\r\n", 0)]
    public void Appending_keeps_the_file_as_it_was_and_skips_what_it_holds(string existing, string expected, int added) =>
        Assert.Equal((expected, added), IgnoreFileText.Append(existing, ["/a"]));

    [Fact]
    public void Appending_several_lines_drops_empty_ones_and_repeats()
    {
        Assert.Equal(("x\n/a\n*.log\n", 2), IgnoreFileText.Append("x\n", ["/a", "", "*.log", "/a", "x"]));
    }

    [Fact]
    public async Task Ignoring_an_untracked_file_appends_to_the_chosen_file_and_says_where()
    {
        var a = await _h.OpenAAsync(Untracked("logs/a.log"), Harness.Modified("b.txt"));

        var outcome = await _h.Ignore.IgnoreAsync(new IgnoreRequest(a.Session.Id, a.Revision, ["logs/a.log"], ["/logs/a.log"], IgnoreDestination.Clone));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Added '/logs/a.log' to this clone's exclude file.", outcome.Message);
        Assert.Equal((Harness.RepoA, IgnoreDestination.Clone), (_h.Ignores.AppendCalls[^1].Root, _h.Ignores.AppendCalls[^1].Destination));
        Assert.Equal("/logs/a.log\n", _h.Ignores.Files[IgnoreDestination.Clone]);
    }

    [Fact]
    public async Task Outcomes_count_the_patterns_added_and_say_when_none_were_new()
    {
        var a = await _h.OpenAAsync(Untracked("a.log"), Untracked("b.log"));
        _h.Ignores.Files[IgnoreDestination.Repository] = "/a.log\n";

        var some = await _h.Ignore.IgnoreAsync(new IgnoreRequest(a.Session.Id, a.Revision, ["a.log", "b.log"], ["/a.log", "/b.log"], IgnoreDestination.Repository));
        Assert.Equal("Added 1 pattern to .gitignore.", some.Message);

        var b = _h.Sessions.Current!;
        var none = await _h.Ignore.IgnoreAsync(new IgnoreRequest(b.Session.Id, b.Revision, ["a.log"], ["/a.log"], IgnoreDestination.Repository));
        Assert.Equal("Already in .gitignore: nothing added.", none.Message);

        var c = _h.Sessions.Current!;
        _h.Ignores.Files.Clear();
        var both = await _h.Ignore.IgnoreAsync(new IgnoreRequest(c.Session.Id, c.Revision, ["a.log", "b.log"], ["*.log", "/a.log"], IgnoreDestination.Global));
        Assert.Equal("Added 2 patterns to your global ignore file.", both.Message);
    }

    [Fact]
    public async Task A_tracked_or_vanished_file_or_a_broken_line_is_refused_and_nothing_is_written()
    {
        var a = await _h.OpenAAsync(Untracked("a.log"), Harness.Modified("b.txt"));

        var tracked = await _h.Ignore.IgnoreAsync(new IgnoreRequest(a.Session.Id, a.Revision, ["b.txt"], ["/b.txt"], IgnoreDestination.Repository));
        var gone = await _h.Ignore.IgnoreAsync(new IgnoreRequest(a.Session.Id, a.Revision, ["c.log"], ["/c.log"], IgnoreDestination.Repository));
        var broken = await _h.Ignore.IgnoreAsync(new IgnoreRequest(a.Session.Id, a.Revision, ["a.log"], ["/a\n.log"], IgnoreDestination.Repository));
        var empty = await _h.Ignore.IgnoreAsync(new IgnoreRequest(a.Session.Id, a.Revision, ["a.log"], [""], IgnoreDestination.Repository));

        Assert.All(new[] { tracked, gone, broken, empty }, outcome => Assert.Equal(OperationStatus.Rejected, outcome.Status));
        Assert.Contains("Only untracked files can be ignored", tracked.Message);
        Assert.Contains("no longer listed", gone.Message);
        Assert.Empty(_h.Ignores.AppendCalls);
    }

    [Fact]
    public async Task Locating_a_destination_reads_the_open_repository_and_a_failure_gives_no_path()
    {
        Assert.Null(await _h.Ignore.LocateAsync(IgnoreDestination.Repository));

        await _h.OpenAAsync(Untracked("a.log"));
        Assert.Equal(FakeIgnores.PathOf(Harness.RepoA, IgnoreDestination.Clone), await _h.Ignore.LocateAsync(IgnoreDestination.Clone));

        _h.Ignores.Failure = new InvalidOperationException("no git");
        Assert.Null(await _h.Ignore.LocateAsync(IgnoreDestination.Global));
    }
}
