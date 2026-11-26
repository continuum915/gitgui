using GitGui.App.Palette;

namespace GitGui.UnitTests.Presentation;

/// <summary>The ranked subsequence matcher (pure).</summary>
public sealed class PaletteMatcherTests
{
    // Matched characters shown in brackets: "[F]etch".
    private static string? Show(string label, string query) =>
        PaletteMatcher.Match(label, query) is { } match ? Bracket(label, match) : null;

    private static string Bracket(string label, PaletteMatch match)
    {
        var text = label;
        foreach (var range in match.Ranges.Reverse())
        {
            text = text.Insert(range.Start + range.Length, "]").Insert(range.Start, "[");
        }

        return text;
    }

    private static string[] Ranked(string query, params string[] labels) =>
        PaletteMatcher.Rank(labels, label => PaletteMatcher.Match(label, query)).Select(pair => pair.Item).ToArray();

    // Same cases as the branch picker's matcher, so the two agree on what matches.
    [Theory]
    [InlineData("feature/transfer-limits", "ftl", true)]
    [InlineData("feature/transfer-limits", "FEAT", true)]
    [InlineData("feature/transfer-limits", "limits", true)]
    [InlineData("feature/transfer-limits", "zz", false)]
    [InlineData("main", "mian", false)]
    [InlineData("main", "", true)]
    public void Matching_is_a_case_insensitive_subsequence(string label, string query, bool expected) =>
        Assert.Equal(expected, PaletteMatcher.Match(label, query) is not null);

    [Fact]
    public void Ranks_exact_then_prefix_then_word_start_then_contiguous_then_scattered()
    {
        Assert.Equal(
            ["push", "Push to origin", "Force push", "Unpushed", "Pause hunk"],
            Ranked("push", "Pause hunk", "Unpushed", "Force push", "Push to origin", "push"));
    }

    [Fact]
    public void Initials_count_as_word_starts_and_beat_contiguous()
    {
        Assert.Equal(["feature/transfer-limits", "aftlo"], Ranked("ftl", "aftlo", "feature/transfer-limits"));
        Assert.Equal("[f]eature/[t]ransfer-[l]imits", Show("feature/transfer-limits", "ftl"));
    }

    [Theory]
    [InlineData(' ')]
    [InlineData('/')]
    [InlineData('-')]
    [InlineData('_')]
    [InlineData('.')]
    public void Words_start_after_separators(char separator)
    {
        var label = $"abc{separator}stash";
        Assert.Equal([label, "abcstash"], Ranked("stash", "abcstash", label));
    }

    [Fact]
    public void Shorter_label_wins_a_tie_and_equal_scores_keep_input_order()
    {
        Assert.Equal(["Fetch", "Fetch all"], Ranked("fe", "Fetch all", "Fetch"));
        Assert.Equal(["Pull", "Push"], Ranked("pu", "Pull", "Push"));
        Assert.Equal(["Push", "Pull"], Ranked("pu", "Push", "Pull"));
    }

    [Fact]
    public void Ranges_are_merged_runs()
    {
        Assert.Equal("[Stage] all", Show("Stage all", "stage"));
        Assert.Equal("[S]t[a]ge a[l]l", Show("Stage all", "sal"));
        Assert.Equal("Show [Hist]ory", Show("Show History", "hist"));
        Assert.Equal("[Fetch]", Show("Fetch", "FETCH"));
    }

    [Fact]
    public void Query_is_trimmed_and_an_empty_query_matches_everything_neutrally()
    {
        Assert.Equal("[Pu]sh", Show("Push", "  pu "));
        var neutral = PaletteMatcher.Match("anything", "   ");
        Assert.Same(PaletteMatch.Neutral, neutral);
        Assert.Equal(["b", "a", "c"], Ranked("", "b", "a", "c"));
    }

    [Fact]
    public void Aliases_match_without_highlight_and_rank_below_a_label_match_of_the_same_tier()
    {
        string[] darkAliases = ["dark"];
        var viaAlias = PaletteMatcher.Match("Theme: Dark", ["night"], "night");
        Assert.NotNull(viaAlias);
        Assert.Empty(viaAlias.Ranges);

        var direct = PaletteMatcher.Match("Theme: Dark", darkAliases, "theme");
        Assert.Equal("[Theme]: Dark", Bracket("Theme: Dark", direct!));

        var labelPrefix = PaletteMatcher.Match("Sync", "sync")!;
        var aliasPrefix = PaletteMatcher.Match("Fetch", ["sync"], "sync")!;
        Assert.True(labelPrefix.Score > aliasPrefix.Score);
        Assert.Null(PaletteMatcher.Match("Fetch", ["sync"], "zz"));
    }

    [Fact]
    public void A_file_name_match_ranks_above_a_folder_match_and_highlights_in_the_full_path()
    {
        string[] paths = ["src/commit/Readme.md", "docs/Commit.cs"];
        var ranked = PaletteMatcher.Rank(paths, path => PaletteMatcher.MatchPath(path, "commit")).Select(pair => pair.Item);
        Assert.Equal(["docs/Commit.cs", "src/commit/Readme.md"], ranked);

        var match = PaletteMatcher.MatchPath("docs/Commit.cs", "commit")!;
        Assert.Equal("docs/[Commit].cs", Bracket("docs/Commit.cs", match));
        Assert.Equal("[s]rc/[c]ommit/Readme.md", Bracket("src/commit/Readme.md", PaletteMatcher.MatchPath("src/commit/Readme.md", "sc")!));
        Assert.Equal("[Readme]", Bracket("Readme", PaletteMatcher.MatchPath("Readme", "readme")!));
    }
}
