using System.Text;
using GitGui.Domain.Git;

namespace GitGui.UnitTests;

/// <summary>Parsing conflict text, building the written text, and the "edited since" match.</summary>
public sealed class ConflictTextTests
{
    private static readonly string Open = new string('<', 32) + " CURRENT";
    private static readonly string Base = new string('|', 32) + " BASE";
    private static readonly string Sep = new('=', 32);
    private static readonly string Close = new string('>', 32) + " INCOMING";
    private static readonly ConflictMarkerLabels Labels = new("CURRENT main", "BASE", "INCOMING feat");

    private static string Text(params string[] lines) => string.Join('\n', lines) + "\n";

    /// <summary>The probe's file: both sides changed lines 2 and 5 of a, b, c, d, e.</summary>
    private static string TwoRegions() => Text("a", Open, "B-main", Base, "b", Sep, "B-feat", Close, "c", "d", Open, "E-main", Base, "e", Sep, "E-feat", Close);

    [Fact]
    public void Parse_reads_context_and_regions_with_their_base()
    {
        var document = ConflictText.Parse(TwoRegions());

        Assert.Equal(4, document.Chunks.Count);
        Assert.Equal(["a"], Assert.IsType<ContextChunk>(document.Chunks[0]).Lines);
        var first = Assert.IsType<ConflictRegion>(document.Chunks[1]);
        Assert.Equal(1, first.Index);
        Assert.Equal(["B-main"], first.Ours);
        Assert.Equal(["b"], first.Base);
        Assert.Equal(["B-feat"], first.Theirs);
        Assert.Equal(["c", "d"], Assert.IsType<ContextChunk>(document.Chunks[2]).Lines);
        Assert.Equal(2, Assert.IsType<ConflictRegion>(document.Chunks[3]).Index);
        Assert.True(document.EndsWithNewline);
        Assert.Equal(2, document.RegionCount);
    }

    [Fact]
    public void Parse_handles_empty_sides_and_a_region_at_the_start()
    {
        var document = ConflictText.Parse(Text(Open, Base, Sep, "added", Close, "tail"));

        var region = Assert.IsType<ConflictRegion>(document.Chunks[0]);
        Assert.Empty(region.Ours);
        Assert.Empty(region.Base);
        Assert.Equal(["added"], region.Theirs);
        Assert.Equal(["tail"], Assert.IsType<ContextChunk>(document.Chunks[1]).Lines);
    }

    [Fact]
    public void Content_that_looks_like_short_markers_stays_content()
    {
        var document = ConflictText.Parse(Text("<<<<<<< HEAD", "=======", Open, ">>>>>>> x", Base, Sep, "t", Close));

        Assert.Equal(["<<<<<<< HEAD", "======="], Assert.IsType<ContextChunk>(document.Chunks[0]).Lines);
        Assert.Equal([">>>>>>> x"], Assert.IsType<ConflictRegion>(document.Chunks[1]).Ours);
    }

    [Fact]
    public void Parse_strips_carriage_returns_and_notes_a_missing_final_newline()
    {
        var document = ConflictText.Parse("a\r\nb");

        Assert.Equal(["a", "b"], Assert.IsType<ContextChunk>(Assert.Single(document.Chunks)).Lines);
        Assert.False(document.EndsWithNewline);
    }

    [Fact]
    public void Parse_refuses_an_unclosed_region()
    {
        Assert.Throws<FormatException>(() => ConflictText.Parse(Text("a", Open, "x")));
    }

    [Fact]
    public void Quick_picks_give_each_side_or_both_in_either_order()
    {
        var region = new ConflictRegion(1, ["o1", "o2"], ["b"], ["t"]);

        Assert.Equal(["o1", "o2"], region.Lines(RegionChoice.Current));
        Assert.Equal(["t"], region.Lines(RegionChoice.Incoming));
        Assert.Equal(["o1", "o2", "t"], region.Lines(RegionChoice.Both));
        Assert.Equal(["t", "o1", "o2"], region.Lines(RegionChoice.BothIncomingFirst));
    }

    [Fact]
    public void Build_writes_context_and_results_in_the_line_ending_given()
    {
        var document = ConflictText.Parse(TwoRegions());

        Assert.Equal("a\r\nB-main\r\nc\r\nd\r\nE-feat\r\nmore\r\n", ConflictMerge.Build(document, ["B-main", "E-feat\nmore"], "\r\n"));
    }

    [Fact]
    public void An_empty_result_removes_the_region_and_typed_carriage_returns_are_normalised()
    {
        var document = ConflictText.Parse(TwoRegions());

        Assert.Equal("a\nc\nd\nx\n", ConflictMerge.Build(document, ["", "x\r"], "\n"));
    }

    [Fact]
    public void Build_needs_every_region_settled()
    {
        var document = ConflictText.Parse(TwoRegions());

        Assert.Throws<ArgumentException>(() => ConflictMerge.Build(document, ["x", null], "\n"));
    }

    [Fact]
    public void Build_keeps_a_missing_final_newline()
    {
        var document = ConflictText.Parse("a\n" + Open + "\no\n" + Base + "\n" + Sep + "\nt\n" + Close + "\nlast");

        Assert.Equal("a\nt\nlast", ConflictMerge.Build(document, ["t"], "\n"));
    }

    [Fact]
    public void Save_writes_open_regions_as_standard_markers_with_the_base()
    {
        var document = ConflictText.Parse(TwoRegions());

        var text = ConflictMerge.BuildPartial(document, ["B-main", null], Labels, "\n");

        Assert.Equal(Text("a", "B-main", "c", "d", "<<<<<<< CURRENT main", "E-main", "||||||| BASE", "e", "=======", "E-feat", ">>>>>>> INCOMING feat"), text);
        Assert.Equal(ConflictMatch.Matches, ConflictText.Match(text, ConflictText.Parse(Text("a", "B-main", "c", "d", Open, "E-main", Base, "e", Sep, "E-feat", Close))));
    }

    [Fact]
    public void Working_file_in_the_default_style_matches_the_finer_editor_regions()
    {
        // Git's default style folded both changes (three lines apart) into one region with c and d inside it.
        var working = Text("a", "<<<<<<< HEAD", "B-main", "c", "d", "E-main", "=======", "B-feat", "c", "d", "E-feat", ">>>>>>> feat");

        Assert.Equal(ConflictMatch.Matches, ConflictText.Match(working, ConflictText.Parse(TwoRegions())));
    }

    [Fact]
    public void Working_file_in_zdiff3_with_crlf_matches()
    {
        var working = "a\r\n<<<<<<< ours\r\nB-main\r\n||||||| base\r\nb\r\n=======\r\nB-feat\r\n>>>>>>> theirs\r\nc\r\nd\r\n"
                      + "<<<<<<< ours\r\nE-main\r\n||||||| base\r\ne\r\n=======\r\nE-feat\r\n>>>>>>> theirs\r\n";

        Assert.Equal(ConflictMatch.Matches, ConflictText.Match(working, ConflictText.Parse(TwoRegions())));
    }

    [Fact]
    public void A_hand_edit_outside_the_regions_or_a_broken_marker_is_an_edit()
    {
        var editor = ConflictText.Parse(TwoRegions());

        Assert.Equal(ConflictMatch.Edited, ConflictText.Match(Text("A", "<<<<<<< HEAD", "B-main", "c", "d", "E-main", "=======", "B-feat", "c", "d", "E-feat", ">>>>>>> feat"), editor));
        Assert.Equal(ConflictMatch.Edited, ConflictText.Match(Text("a", "<<<<<<< HEAD", "B-main"), editor));
    }

    [Fact]
    public void A_file_saved_with_one_region_settled_is_recovered()
    {
        var editor = ConflictText.Parse(TwoRegions());
        var saved = ConflictMerge.BuildPartial(editor, ["B-main\nextra", null], Labels, "\r\n");

        Assert.Equal(["B-main\nextra", null], ConflictRecovery.Recover(saved, editor));
    }

    [Fact]
    public void A_file_saved_with_every_region_settled_is_recovered_without_markers()
    {
        var editor = ConflictText.Parse(TwoRegions());

        Assert.Equal(["", "E-feat"], ConflictRecovery.Recover(ConflictMerge.Build(editor, ["", "E-feat"], "\n"), editor));
    }

    [Fact]
    public void Recovery_fails_on_a_hand_edit_in_the_context_or_a_changed_open_region()
    {
        var editor = ConflictText.Parse(TwoRegions());
        var saved = ConflictMerge.BuildPartial(editor, ["x", null], Labels, "\n");

        Assert.Null(ConflictRecovery.Recover(saved.Replace("c\n", "C\n", StringComparison.Ordinal), editor));
        Assert.Null(ConflictRecovery.Recover(saved.Replace("E-main", "E-other", StringComparison.Ordinal), editor));
    }

    [Fact]
    public void No_markers_left_is_its_own_answer()
    {
        Assert.Equal(ConflictMatch.NoMarkers, ConflictText.Match(Text("a", "resolved"), ConflictText.Parse(TwoRegions())));
    }

    [Fact]
    public void A_larger_marker_size_from_an_attribute_is_read()
    {
        var working = Text("a", "<<<<<<<<<< HEAD", "B-main", "=======", "still ours", "==========", "B-feat", ">>>>>>>>>> feat");

        var document = ConflictText.ParseMarkers(working)!;

        Assert.Equal(["B-main", "=======", "still ours"], Assert.IsType<ConflictRegion>(document.Chunks[1]).Ours);
    }

    [Theory]
    [InlineData("a\r\nb\r\nc\n", "\r\n")]
    [InlineData("a\nb\nc\r\n", "\n")]
    [InlineData("single", "\n")]
    public void The_dominant_line_ending_is_used(string text, string expected)
    {
        Assert.Equal(expected, ConflictMerge.DominantLineEnding(text));
    }

    [Fact]
    public void Encodings_round_trip_with_their_byte_order_marks()
    {
        foreach (var (bytes, encoding) in new (byte[], ConflictEncoding)[]
                 {
                     (Encoding.UTF8.GetBytes("héllo"), ConflictEncoding.Utf8),
                     ([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("héllo")], ConflictEncoding.Utf8Bom),
                     ([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("héllo")], ConflictEncoding.Utf16LeBom),
                     ([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("héllo")], ConflictEncoding.Utf16BeBom)
                 })
        {
            Assert.Equal(encoding, ConflictFileText.Detect(bytes));
            var text = ConflictFileText.Decode(bytes, encoding);
            Assert.Equal("héllo", text);
            Assert.Equal(bytes, ConflictFileText.Encode(text!, encoding));
        }
    }

    [Fact]
    public void Bytes_that_are_not_utf8_are_unsupported()
    {
        byte[] latin1 = [0x68, 0xE9, 0x6C];

        Assert.Equal(ConflictEncoding.Unsupported, ConflictFileText.Detect(latin1));
        Assert.Null(ConflictFileText.Decode(latin1, ConflictEncoding.Unsupported));
    }
}
