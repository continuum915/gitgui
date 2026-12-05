using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Delete tag…: here, on origin, both; what origin said; the danger callout; and the refusals.</summary>
public sealed class TagDeleteTests
{
    private const string CommitId = "1111111111aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly Ui _ui = new();

    private TagListViewModel Tags => _ui.SidebarLists.Tags;

    private async Task OpenAsync(params string[] names)
    {
        _ui.H.Tags.Tags.AddRange(names.Select(name => new GitTag(name, CommitId, false, null)));
        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Tags.Count == names.Length);
    }

    private async Task<TagDeleteForm> ShowAsync(string name, bool waitForCheck = true)
    {
        Tags.Delete.DeleteCommand.Execute(name);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is TagDeleteForm);
        var form = (TagDeleteForm)_ui.Overlay.Dialog!.Body!;
        if (waitForCheck)
        {
            await Ui.UntilAsync(() => !form.IsChecking);
        }

        return form;
    }

    private DialogButton DeleteButton => _ui.Overlay.Dialog!.Buttons.Single(button => button.Result == DialogViewModel.Confirmed);

    [Fact]
    public async Task A_tag_only_here_is_deleted_here_and_origin_is_not_offered()
    {
        await OpenAsync("v1.0");
        var form = await ShowAsync("v1.0");

        Assert.Equal("Delete tag v1.0", _ui.Overlay.Dialog!.Title);
        Assert.False(form.CanDeleteOnRemote);
        Assert.Equal("v1.0 is not on origin.", form.RemoteText);
        Assert.Equal("git tag -d v1.0", form.Command);
        DeleteButton.Command.Execute(null);

        await Ui.UntilAsync(() => _ui.H.Tags.DeletedHere.Count == 1);
        Assert.Empty(_ui.H.Tags.DeletedOnRemote);
        await Ui.UntilAsync(() => _ui.State.Message == "Deleted v1.0 here.");
        await Ui.UntilAsync(() => Tags.Count == 0);
    }

    [Fact]
    public async Task A_tag_on_origin_can_be_deleted_in_both_places_with_a_danger_callout()
    {
        _ui.H.Tags.OnRemote.Add("v1.0");
        await OpenAsync("v1.0");
        var form = await ShowAsync("v1.0");
        Assert.True(form.CanDeleteOnRemote);
        Assert.Equal("v1.0 is on origin.", form.RemoteText);
        Assert.Empty(_ui.Overlay.Dialog!.Callouts);

        form.OnRemote = true;

        Assert.Equal(CalloutKind.Danger, Assert.Single(_ui.Overlay.Dialog.Callouts).Kind);
        Assert.Equal("git push --delete origin refs/tags/v1.0\ngit tag -d v1.0", form.Command);
        DeleteButton.Command.Execute(null);
        await Ui.UntilAsync(() => _ui.State.Message == "Deleted v1.0 here and on origin.");
        Assert.Equal(("origin", "v1.0"), Assert.Single(_ui.H.Tags.DeletedOnRemote));
        Assert.Equal(["v1.0"], _ui.H.Tags.DeletedHere);
    }

    [Fact]
    public async Task Only_on_origin_keeps_the_tag_here()
    {
        _ui.H.Tags.OnRemote.Add("v1.0");
        await OpenAsync("v1.0");
        var form = await ShowAsync("v1.0");

        form.Here = false;
        form.OnRemote = true;
        DeleteButton.Command.Execute(null);

        await Ui.UntilAsync(() => _ui.State.Message == "Deleted v1.0 on origin. It is still here.");
        Assert.Empty(_ui.H.Tags.DeletedHere);
    }

    [Fact]
    public async Task Nothing_ticked_cannot_be_confirmed()
    {
        await OpenAsync("v1.0");
        var form = await ShowAsync("v1.0");

        form.Here = false;

        Assert.False(form.CanDelete);
        Assert.False(DeleteButton.Command.CanExecute(null));
    }

    [Fact]
    public async Task An_unreachable_origin_still_allows_deleting_here()
    {
        _ui.H.Tags.RemoteFailure = new InvalidOperationException("Could not resolve host");
        await OpenAsync("v1.0");
        var form = await ShowAsync("v1.0");

        Assert.False(form.CanDeleteOnRemote);
        Assert.Equal("Couldn't ask the remote: Could not resolve host", form.RemoteText);
        Assert.True(DeleteButton.Command.CanExecute(null));
    }

    [Fact]
    public async Task While_origin_is_asked_the_dialog_says_so_and_deleting_here_already_works()
    {
        _ui.H.Tags.RemoteHold = new TaskCompletionSource();
        await OpenAsync("v1.0");

        var form = await ShowAsync("v1.0", waitForCheck: false);

        Assert.True(form.IsChecking);
        Assert.Equal("Checking origin…", form.RemoteText);
        Assert.True(DeleteButton.Command.CanExecute(null));
        _ui.H.Tags.RemoteHold.SetResult();
        await Ui.UntilAsync(() => !form.IsChecking);
    }

    [Fact]
    public async Task A_failed_remote_delete_keeps_the_tag_here()
    {
        _ui.H.Tags.OnRemote.Add("v1.0");
        await OpenAsync("v1.0");
        _ui.H.Tags.PushFailure = new InvalidOperationException("permission denied");
        var form = await ShowAsync("v1.0");

        form.OnRemote = true;
        DeleteButton.Command.Execute(null);

        await Ui.UntilAsync(() => _ui.State.Severity == MessageSeverity.Error);
        Assert.Empty(_ui.H.Tags.DeletedHere);
        Assert.Equal(1, Tags.Count);
    }
}
