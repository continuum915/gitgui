using GitGui.App.ViewModels;

namespace GitGui.UnitTests.Presentation;

/// <summary>Parsing unified diffs for display, and pairing them into split rows (pure functions).</summary>
public sealed class DiffDocumentTests
{
    private const string Header = "diff --git a/x b/x\nindex 1..2 100644\n--- a/x\n+++ b/x\n";

    private static DiffLineViewModel L(DiffLineKind kind, string text, int? oldNo, int? newNo) => new(kind, text, oldNo, newNo);

    [Fact]
    public void File_headers_are_dropped_and_lines_are_numbered_from_the_hunk_header()
    {
        var document = DiffLines.Parse(Header + "@@ -10,3 +10,4 @@ class Account\n keep\n-old\n+new\n+more\n tail\n");

        var hunk = Assert.IsType<DiffHunkRow>(document.Unified[0]);
        Assert.Equal("@@ -10,3 +10,4 @@", hunk.Range);
        Assert.Equal("class Account", hunk.Context);
        Assert.Equal(
            [L(DiffLineKind.Context, "keep", 10, 10), L(DiffLineKind.Removed, "old", 11, null), L(DiffLineKind.Added, "new", null, 11), L(DiffLineKind.Added, "more", null, 12), L(DiffLineKind.Context, "tail", 12, 13)],
            document.Lines);
        Assert.Equal((2, 1, false), (document.Added, document.Removed, document.Truncated));
    }

    [Fact]
    public void Hunk_content_that_looks_like_a_file_header_stays_code_and_notes_are_kept()
    {
        var document = DiffLines.Parse(Header + "@@ -1 +1 @@\n--- a dashed line removed\n+++ a plus line added\n\\ No newline at end of file\n");

        Assert.Equal(
            [L(DiffLineKind.Removed, "-- a dashed line removed", 1, null), L(DiffLineKind.Added, "++ a plus line added", null, 1), L(DiffLineKind.Note, "No newline at end of file", null, null)],
            document.Lines);
    }

    [Fact]
    public void A_header_only_diff_has_no_rows_and_text_without_hunks_is_shown_unnumbered()
    {
        Assert.False(DiffLines.Parse("diff --git a/x b/x\nold mode 100644\nnew mode 100755\n").HasRows);

        var loose = DiffLines.Parse("+from a.txt");
        Assert.Equal([L(DiffLineKind.Added, "from a.txt", null, null)], loose.Lines);
    }

    [Fact]
    public void An_empty_context_line_is_kept_and_the_trailing_newline_is_not_a_line()
    {
        // The last context line lost its leading space (as in pasted or trimmed text); the hunk counts say it is a line.
        var document = DiffLines.Parse(Header + "@@ -1,3 +1,3 @@\n \n-a\n+b\n\n");

        Assert.Equal(4, document.Lines.Count);
        Assert.Equal(L(DiffLineKind.Context, string.Empty, 1, 1), document.Lines[0]);
        Assert.Equal(L(DiffLineKind.Context, string.Empty, 3, 3), document.Lines[3]);
    }

    [Fact]
    public void Very_long_diffs_are_truncated_for_display()
    {
        var document = DiffLines.Parse(string.Join('\n', Enumerable.Repeat("+x", DiffLines.MaxLines + 50)));

        Assert.True(document.Truncated);
        Assert.Equal(DiffLines.MaxLines, document.Lines.Count);
    }

    [Fact]
    public void Split_pairs_a_removal_run_with_the_additions_after_it_row_by_row()
    {
        var document = DiffLines.Parse(Header + "@@ -1,5 +1,4 @@\n keep\n-a1\n-a2\n-a3\n+b1\n+b2\n tail\n");

        var rows = DiffLines.Split(document.Unified);

        Assert.IsType<DiffHunkRow>(rows[0]);
        var split = rows.Skip(1).Cast<DiffSplitRow>().ToArray();
        Assert.Equal(["keep|keep", "a1|b1", "a2|b2", "a3|", "tail|tail"], split.Select(row => $"{row.Left?.Text}|{row.Right?.Text}"));
        Assert.Equal(("4", "", false), (split[3].LeftNumber, split[3].RightNumber, split[3].HasRight)); // filler on the right
        Assert.Equal(("5", "4"), (split[4].LeftNumber, split[4].RightNumber));
    }

    [Fact]
    public void Split_keeps_lone_additions_on_the_right_and_starts_a_new_run_after_additions()
    {
        var unified = DiffLines.Parse(Header + "@@ -1,2 +1,2 @@\n+new\n-x\n+y\n-z\n").Unified;

        var split = DiffLines.Split(unified).OfType<DiffSplitRow>().ToArray();

        // "+new" has no removal before it; "-x +y" pair; "-z" follows additions, so it opens its own run.
        Assert.Equal(["|new", "x|y", "z|"], split.Select(row => $"{row.Left?.Text}|{row.Right?.Text}"));
    }

    [Fact]
    public void Split_passes_hunk_headers_and_notes_through()
    {
        var unified = DiffLines.Parse(Header + "@@ -1 +1 @@\n-a\n+b\n\\ No newline at end of file\n@@ -9 +9 @@\n c\n").Unified;

        var kinds = DiffLines.Split(unified).Select(row => row.GetType().Name).ToArray();

        Assert.Equal([nameof(DiffHunkRow), nameof(DiffSplitRow), nameof(DiffLineViewModel), nameof(DiffHunkRow), nameof(DiffSplitRow)], kinds);
    }
}
