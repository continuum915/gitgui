using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Check out… on a tag: the detached-HEAD explanation, Create a branch here…, Check out detached, and the refusals.</summary>
public sealed class TagCheckOutTests
{
    private const string CommitId = "1111111111aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly Ui _ui = new();

    private TagListViewModel Tags => _ui.SidebarLists.Tags;

    private async Task OpenAsync()
    {
        _ui.H.Tags.Tags.Add(new GitTag("v1.0", CommitId, true, null));
        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Tags.Count == 1);
    }

    private async Task ChooseAsync(string result)
    {
        Tags.CheckOut.CheckOutCommand.Execute(Tags.Rows[0]);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Title == "Check out v1.0");
        _ui.Overlay.Dialog!.Buttons.Single(button => button.Result == result).Command.Execute(null);
    }

    [Fact]
    public async Task The_dialog_explains_detached_head_and_recommends_a_branch()
    {
        await OpenAsync();

        Tags.CheckOut.CheckOutCommand.Execute(Tags.Rows[0]);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);

        var dialog = _ui.Overlay.Dialog!;
        Assert.Contains("detached HEAD", dialog.Subtitle);
        Assert.Equal("git switch --detach refs/tags/v1.0", dialog.Command);
        Assert.Equal(["Cancel", "Check out detached", "Create a branch here…"], dialog.Buttons.Select(button => button.Label));
        Assert.True(dialog.Buttons[^1].IsPrimary);
    }

    [Fact]
    public async Task Create_a_branch_here_opens_the_create_branch_dialog_with_the_tag_as_a_start()
    {
        await OpenAsync();

        await ChooseAsync(TagCheckOutViewModel.BranchResult);

        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is BranchCreateAtForm);
        var form = (BranchCreateAtForm)_ui.Overlay.Dialog!.Body!;
        Assert.Equal(CommitId, form.Commit.Id);
        Assert.Contains(form.Starts, start => start.Start.Label == "v1.0");
        Assert.Empty(_ui.H.Tags.CheckedOut);
    }

    [Fact]
    public async Task Check_out_detached_switches_and_says_head_is_detached()
    {
        await OpenAsync();

        await ChooseAsync(TagCheckOutViewModel.DetachedResult);

        await Ui.UntilAsync(() => _ui.H.Tags.CheckedOut.Count == 1);
        Assert.Equal("v1.0", _ui.H.Tags.CheckedOut[0]);
        await Ui.UntilAsync(() => _ui.State.Message?.StartsWith("Checked out v1.0. HEAD is detached", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Git_refusing_because_of_local_changes_is_shown_as_an_error()
    {
        await OpenAsync();
        _ui.H.Tags.CheckOutFailure = new InvalidOperationException("Git refused to check out v1.0, so nothing was changed.");

        await ChooseAsync(TagCheckOutViewModel.DetachedResult);

        await Ui.UntilAsync(() => _ui.State.Severity == MessageSeverity.Error);
        Assert.Contains("Git refused to check out v1.0", _ui.State.Message);
    }

    [Fact]
    public async Task A_tag_deleted_meanwhile_is_not_checked_out()
    {
        await OpenAsync();
        _ui.H.Tags.Tags.Clear();

        await ChooseAsync(TagCheckOutViewModel.DetachedResult);

        await Ui.UntilAsync(() => _ui.State.Message == "The tag v1.0 no longer exists; nothing was checked out.");
        Assert.Empty(_ui.H.Tags.CheckedOut);
    }

    [Fact]
    public void The_commit_handed_to_create_branch_carries_the_tag()
    {
        var commit = TagCheckOutViewModel.Commit(new GitTag("v1.0", CommitId, false, null));

        Assert.Equal(CommitId, commit.Id);
        Assert.Equal(new GitCommitRef("v1.0", GitRefKind.Tag), Assert.Single(commit.Refs));
    }
}
