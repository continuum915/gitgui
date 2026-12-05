using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The sidebar's TAGS section: newest first, filter, fold, notes, and showing a tag's commit in History.</summary>
public sealed class TagListTests
{
    private readonly Ui _ui = new();

    private TagListViewModel Tags => _ui.SidebarLists.Tags;

    private static GitTag Tag(string name, string commit, bool annotated = false) => new(name, commit, annotated, null);

    private async Task OpenAsync(params GitTag[] tags)
    {
        _ui.H.Tags.Tags.AddRange(tags);
        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Tags.Count == tags.Length && (tags.Length > 0 || Tags.HasNote));
    }

    [Fact]
    public async Task Tags_are_listed_in_the_order_git_gives_with_short_ids_and_the_annotated_marker()
    {
        await OpenAsync(Tag("v2.0", "2222222222aa", annotated: true), Tag("v1.0", "1111111111bb"));

        Assert.Equal(["v2.0", "v1.0"], Tags.Rows.Select(row => row.Name));
        Assert.Equal(("22222222", true), (Tags.Rows[0].ShortId, Tags.Rows[0].IsAnnotated));
        Assert.False(Tags.Rows[1].IsAnnotated);
        Assert.False(Tags.HasNote);
    }

    [Fact]
    public async Task No_tags_says_so()
    {
        await OpenAsync();

        Assert.Equal("No tags", Tags.Note);
    }

    [Fact]
    public async Task The_filter_shows_matching_names_and_says_when_none_match()
    {
        await OpenAsync(Tag("v2.0", "2222222222"), Tag("v1.0", "1111111111"), Tag("release-1", "3333333333"));

        Tags.Filter = "V1";
        Assert.Equal(["v1.0"], Tags.Rows.Select(row => row.Name));

        Tags.Filter = "nothing";
        Assert.Empty(Tags.Rows);
        Assert.Equal("No tags match", Tags.Note);

        Tags.ClearFilterCommand.Execute(null);
        Assert.Equal(3, Tags.Rows.Count);
    }

    [Fact]
    public async Task The_filter_box_shows_only_once_there_are_many_tags()
    {
        await OpenAsync(Enumerable.Range(1, TagListViewModel.FilterThreshold).Select(n => Tag($"v{n}", $"{n:D10}")).ToArray());
        Assert.False(Tags.ShowsFilter);

        _ui.H.Tags.Tags.Add(Tag("v99", "9999999999"));
        Tags.Reload();
        await Ui.UntilAsync(() => Tags.Count == TagListViewModel.FilterThreshold + 1);

        Assert.True(Tags.ShowsFilter);
    }

    [Fact]
    public async Task The_header_folds_and_unfolds_the_section()
    {
        await OpenAsync(Tag("v1.0", "1111111111"));

        Tags.ToggleExpandedCommand.Execute(null);
        Assert.False(Tags.IsExpanded);
        Assert.Equal("Show the tags", Tags.ToggleTooltip);

        Tags.ToggleExpandedCommand.Execute(null);
        Assert.True(Tags.IsExpanded);
    }

    [Fact]
    public async Task A_tag_that_cannot_be_read_says_why()
    {
        _ui.H.Tags.ListFailure = new InvalidOperationException("bad ref");
        await _ui.H.OpenAAsync();

        await Ui.UntilAsync(() => Tags.HasNote);

        Assert.Equal("Could not read the tags: bad ref", Tags.Note);
    }

    [Fact]
    public async Task A_new_snapshot_reads_the_tags_again()
    {
        await OpenAsync(Tag("v1.0", "1111111111"));
        _ui.H.Tags.Tags.Insert(0, Tag("v1.1", "1212121212"));

        await _ui.Bar.RefreshCommand.ExecuteAsync(null);

        await Ui.UntilAsync(() => Tags.Count == 2);
        Assert.Equal("v1.1", Tags.Rows[0].Name);
    }

    [Fact]
    public async Task While_the_sidebar_is_hidden_nothing_is_read()
    {
        _ui.SidebarLists.IsActive = false;
        _ui.H.Tags.Tags.Add(Tag("v1.0", "1111111111"));

        await _ui.H.OpenAAsync();
        await Task.Delay(50);

        Assert.Equal(0, _ui.H.Tags.ListCalls);
        _ui.SidebarLists.IsActive = true;
        await Ui.UntilAsync(() => Tags.Count == 1);
    }

    [Fact]
    public async Task Clicking_a_tag_shows_its_commit_in_history()
    {
        var commit = new GitCommitSummary("1111111111aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Release", "Ada", DateTimeOffset.Now, ["0000000000"]);
        _ui.H.Git.Log.Add(commit);
        await OpenAsync(Tag("v1.0", commit.Id));

        Tags.SelectCommand.Execute(Tags.Rows[0]);

        await Ui.UntilAsync(() => _ui.History.SelectedCommit?.Summary.Id == commit.Id);
        Assert.True(_ui.Workspace.IsHistory);
    }
}
