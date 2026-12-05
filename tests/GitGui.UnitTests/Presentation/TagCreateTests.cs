using GitGui.App.ViewModels;
using GitGui.Application.Tags;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Create tag…: the dialog, its checks and command, the entry points, and the refusals.</summary>
public sealed class TagCreateTests
{
    private const string CommitId = "1111111111aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string HeadId = "2222222222bbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private readonly Ui _ui = new();

    private TagCreateViewModel Create => _ui.SidebarLists.Tags.Create;

    private async Task OpenAsync()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = HeadId } });
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    private async Task<TagCreateForm> ShowAsync(object? target)
    {
        Create.ShowCommand.Execute(target);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is TagCreateForm);
        return (TagCreateForm)_ui.Overlay.Dialog!.Body!;
    }

    private async Task ConfirmAsync()
    {
        _ui.Overlay.Dialog!.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await Ui.UntilAsync(() => _ui.H.Tags.Created.Count > 0 && _ui.State.Message?.StartsWith("Created", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task A_name_without_a_message_makes_a_lightweight_tag_and_the_list_shows_it()
    {
        await OpenAsync();
        var form = await ShowAsync(new TagTarget(CommitId, "11111111", "Release"));
        Assert.Equal("Create tag at 11111111", _ui.Overlay.Dialog!.Title);

        form.Name = "v1.0";
        Assert.Equal("git tag v1.0 11111111", form.Command);
        Assert.Equal("git tag v1.0 11111111", _ui.Overlay.Dialog.Command);
        await ConfirmAsync();

        Assert.Equal(("v1.0", null, CommitId), Assert.Single(_ui.H.Tags.Created));
        Assert.Equal("Created tag v1.0 at 11111111.", _ui.State.Message);
        await Ui.UntilAsync(() => _ui.SidebarLists.Tags.Count == 1);
    }

    [Fact]
    public async Task A_message_makes_an_annotated_tag()
    {
        await OpenAsync();
        var form = await ShowAsync(new TagTarget(CommitId, "11111111", "Release"));

        form.Name = "v2.0";
        form.Message = "Second \"big\" release";

        Assert.True(form.IsAnnotated);
        Assert.StartsWith("Annotated tag", form.Kind);
        Assert.Equal("git tag -a v2.0 -m \"Second \\\"big\\\" release\" 11111111", form.Command);
        await ConfirmAsync();
        Assert.Equal(("v2.0", "Second \"big\" release", CommitId), Assert.Single(_ui.H.Tags.Created));
        Assert.Equal("Created annotated tag v2.0 at 11111111.", _ui.State.Message);
    }

    [Theory]
    [InlineData("has space", "is not a valid tag name")]
    [InlineData("-dash", "is not a valid tag name")]
    [InlineData("a..b", "is not a valid tag name")]
    [InlineData("v0.9", "already exists")]
    public async Task Bad_or_taken_names_are_explained_and_cannot_be_created(string name, string problem)
    {
        _ui.H.Tags.Tags.Add(new GitTag("v0.9", CommitId, false, null));
        await OpenAsync();
        await Ui.UntilAsync(() => _ui.SidebarLists.Tags.Count == 1);
        var form = await ShowAsync(new TagTarget(CommitId, "11111111", "Release"));

        form.Name = name;

        Assert.Contains(problem, form.Problem);
        Assert.False(form.CanCreate);
        Assert.False(_ui.Overlay.Dialog!.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.CanExecute(null));
    }

    [Fact]
    public async Task Without_a_target_it_tags_head()
    {
        await OpenAsync();

        var form = await ShowAsync(null);

        Assert.Equal(HeadId, form.Target.CommitId);
        Assert.Equal("HEAD of main", form.Target.Subject);
    }

    [Fact]
    public async Task A_tag_made_meanwhile_is_refused_by_the_workflow()
    {
        await OpenAsync();
        var snapshot = _ui.H.Sessions.Current!;
        _ui.H.Tags.Tags.Add(new GitTag("v1.0", CommitId, false, null));

        var outcome = await _ui.H.TagReads.CreateAsync(new TagCreateRequest(snapshot.Session.Id, snapshot.Revision, "v1.0", null, CommitId));

        Assert.False(outcome.IsSuccess);
        Assert.Equal(TagNames.Taken("v1.0"), outcome.Message);
        Assert.Empty(_ui.H.Tags.Created);
    }

    [Fact]
    public async Task History_rows_offer_create_tag_for_the_selected_commit()
    {
        _ui.H.Git.Log.Add(new GitCommitSummary(CommitId, "Release", "Ada", DateTimeOffset.Now, []));
        await OpenAsync();
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 1);
        var actions = _ui.History.TagActions!;
        Assert.Equal("Select a commit first", actions.Reason(null));

        _ui.History.SelectedCommit = _ui.History.Commits[0];
        actions.CreateCommand.Execute(null);

        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is TagCreateForm);
        Assert.Equal(CommitId, ((TagCreateForm)_ui.Overlay.Dialog!.Body!).Target.CommitId);
    }

    [Fact]
    public async Task The_palette_offers_create_tag_at_head_and_at_the_history_selection()
    {
        await OpenAsync();

        var items = PaletteSources.Tags(_ui.Shell.Sidebar, _ui.Workspace).ToArray();

        var head = Assert.Single(items);
        Assert.Equal("Create tag at HEAD…", head.Label);
        Assert.Null(head.Reason!());
    }
}
