using System.Text;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Cutting a one-hunk patch out of raw diff bytes.</summary>
public sealed class HunkPatchTests
{
    private const string Header = "diff --git a/f.txt b/f.txt\nindex 1111111..2222222 100644\n--- a/f.txt\n+++ b/f.txt\n";
    private const string First = "@@ -1,3 +1,3 @@\n a\n-b\n+B\n c\n";
    private const string Second = "@@ -10,3 +10,3 @@ fn\n x\n-y\n+Y\n z\n";

    private static HunkPatch Parse(string diff) => HunkPatch.Parse(Encoding.UTF8.GetBytes(diff));

    [Fact]
    public void A_diff_splits_into_hunks_with_their_old_start_and_lines()
    {
        var patch = Parse(Header + First + Second);

        Assert.True(patch.IsSupported);
        Assert.Equal([1, 10], patch.Hunks.Select(hunk => hunk.OldStart));
        Assert.Equal([" x", "-y", "+Y", " z"], patch.Hunks[1].Lines);
    }

    [Fact]
    public void Build_cuts_the_header_and_the_matching_hunk()
    {
        var built = Parse(Header + First + Second).Build(10, [" x", "-y", "+Y", " z"]);

        Assert.Equal(Header + Second, Encoding.UTF8.GetString(built!));
    }

    [Fact]
    public void Lines_are_matched_without_crs_or_no_newline_markers()
    {
        var crlf = Header + "@@ -1,2 +1,2 @@\n a\r\n-b\r\n+B\n\\ No newline at end of file\n";
        var built = Parse(crlf).Build(1, [" a", "-b", "+B"]);

        Assert.Equal(crlf, Encoding.UTF8.GetString(built!));
    }

    [Fact]
    public void Identical_hunks_are_told_apart_by_the_nearest_old_start()
    {
        var same = "@@ -40,3 +40,3 @@\n a\n-b\n+B\n c\n";
        var built = Parse(Header + First + same).Build(38, [" a", "-b", "+B", " c"]);

        Assert.EndsWith(same, Encoding.UTF8.GetString(built!), StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_that_match_no_hunk_build_nothing() =>
        Assert.Null(Parse(Header + First).Build(1, [" a", "-b", "+C", " c"]));

    [Theory]
    [InlineData("diff --git a/f.txt b/f.txt\nnew file mode 100644\nindex 0000000..2222222\n--- /dev/null\n+++ b/f.txt\n@@ -0,0 +1 @@\n+x\n")]
    [InlineData("diff --git a/f.txt b/f.txt\ndeleted file mode 100644\nindex 2222222..0000000\n--- a/f.txt\n+++ /dev/null\n@@ -1 +0,0 @@\n-x\n")]
    [InlineData("diff --git a/f.txt b/g.txt\nsimilarity index 90%\nrename from f.txt\nrename to g.txt\n--- a/f.txt\n+++ b/g.txt\n@@ -1 +1 @@\n-x\n+y\n")]
    [InlineData("diff --git a/f.txt b/f.txt\nold mode 100644\nnew mode 100755\n")]
    [InlineData("diff --git a/f.bin b/f.bin\nindex 1111111..2222222 100644\nBinary files a/f.bin and b/f.bin differ\n")]
    [InlineData("diff --git a/lib b/lib\nindex 1111111..2222222 160000\n--- a/lib\n+++ b/lib\n@@ -1 +1 @@\n-Subproject commit 1111111\n+Subproject commit 2222222\n")]
    [InlineData("")]
    public void Diffs_that_cannot_be_applied_by_hunk_are_unsupported(string diff) =>
        Assert.False(Parse(diff).IsSupported);

    [Fact]
    public void Non_utf8_bytes_are_copied_unchanged()
    {
        var bytes = Encoding.Latin1.GetBytes(Header + "@@ -1 +1 @@\n-café\n+café!\n");
        var patch = HunkPatch.Parse(bytes);

        var built = patch.Build(1, patch.Hunks[0].Lines);

        Assert.Equal(bytes, built);
    }

    [Fact]
    public void Apply_arguments_follow_the_action()
    {
        Assert.Equal(["apply", "--cached", "--whitespace=nowarn", "-"], GitHunkServiceArguments(HunkAction.Stage));
        Assert.Contains("--reverse", GitHunkServiceArguments(HunkAction.Unstage));
        Assert.DoesNotContain("--cached", GitHunkServiceArguments(HunkAction.Discard));
    }

    private static IReadOnlyList<string> GitHunkServiceArguments(HunkAction action) => GitHunkService.ApplyArguments(action);
}
