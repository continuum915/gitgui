using GitGui.App.ViewModels;
using GitGui.Application.Tags;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Push tag, Push all tags, the remote they go to, and Create tag's "Push to origin after creating".</summary>
public sealed class TagPushTests
{
    private const string CommitId = "1111111111aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly Ui _ui = new();

    private TagListViewModel Tags => _ui.SidebarLists.Tags;

    private async Task OpenAsync(params string[] names)
    {
        _ui.H.Tags.Tags.AddRange(names.Select(name => new GitTag(name, CommitId, false, null)));
        await _ui.H.OpenAAsync();
        await Ui.UntilAsync(() => Tags.Count == names.Length && (names.Length > 0 || Tags.HasNote));
    }

    [Fact]
    public async Task A_row_pushes_its_tag_to_origin()
    {
        await OpenAsync("v1.0", "v0.9");

        await Tags.Push.PushCommand.ExecuteAsync(Tags.Rows[1]);

        Assert.Equal(("origin", "v0.9"), Assert.Single(_ui.H.Tags.Pushed));
        Assert.Equal("Pushed v0.9 to origin.", _ui.State.Message);
    }

    [Fact]
    public async Task The_header_pushes_every_tag()
    {
        await OpenAsync("v1.0");

        await Tags.Push.PushAllCommand.ExecuteAsync(null);

        Assert.Equal(("origin", (string?)null), Assert.Single(_ui.H.Tags.Pushed));
        Assert.Equal("Pushed all tags to origin.", _ui.State.Message);
    }

    [Theory]
    [InlineData(new string[0], "This repository has no remote.")]
    [InlineData(new[] { "upstream", "fork" }, "This repository has several remotes and none is called origin.")]
    public async Task Without_a_remote_to_push_to_nothing_is_pushed(string[] remotes, string reason)
    {
        _ui.H.Tags.Remotes.Clear();
        _ui.H.Tags.Remotes.AddRange(remotes);
        await OpenAsync("v1.0");

        await Tags.Push.PushCommand.ExecuteAsync("v1.0");

        Assert.Empty(_ui.H.Tags.Pushed);
        Assert.StartsWith(reason, _ui.State.Message);
    }

    [Fact]
    public async Task The_only_remote_is_used_when_there_is_no_origin()
    {
        _ui.H.Tags.Remotes.Clear();
        _ui.H.Tags.Remotes.Add("github");
        await OpenAsync("v1.0");

        await Tags.Push.PushCommand.ExecuteAsync("v1.0");

        Assert.Equal(("github", "v1.0"), Assert.Single(_ui.H.Tags.Pushed));
    }

    [Fact]
    public async Task A_tag_deleted_meanwhile_is_not_pushed()
    {
        await OpenAsync("v1.0");
        _ui.H.Tags.Tags.Clear();

        await Tags.Push.PushCommand.ExecuteAsync("v1.0");

        Assert.Empty(_ui.H.Tags.Pushed);
        Assert.Equal("The tag v1.0 no longer exists; nothing was pushed.", _ui.State.Message);
    }

    [Fact]
    public async Task Create_with_push_after_creates_then_pushes()
    {
        await OpenAsync();
        var form = await ShowCreateAsync();
        form.Name = "v2.0";
        form.PushAfter = true;
        Assert.EndsWith("\ngit push origin refs/tags/v2.0", form.Command);

        Confirm();

        await Ui.UntilAsync(() => _ui.H.Tags.Pushed.Count == 1);
        Assert.Equal(("v2.0", (string?)null, CommitId), Assert.Single(_ui.H.Tags.Created));
        Assert.Equal(("origin", "v2.0"), _ui.H.Tags.Pushed[0]);
        await Ui.UntilAsync(() => _ui.State.Message == "Pushed v2.0 to origin.");
    }

    [Fact]
    public async Task A_failed_push_after_creating_keeps_the_tag_and_says_so()
    {
        await OpenAsync();
        _ui.H.Tags.PushFailure = new InvalidOperationException("Authentication failed");
        var form = await ShowCreateAsync();
        form.Name = "v2.0";
        form.PushAfter = true;

        Confirm();

        await Ui.UntilAsync(() => _ui.State.Message?.StartsWith("Created v2.0 here, but pushing it failed", StringComparison.Ordinal) == true);
        Assert.Single(_ui.H.Tags.Created);
        await Ui.UntilAsync(() => Tags.Count == 1);
    }

    private async Task<TagCreateForm> ShowCreateAsync()
    {
        Tags.Create.ShowCommand.Execute(new TagTarget(CommitId, "11111111", "Release"));
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is TagCreateForm);
        return (TagCreateForm)_ui.Overlay.Dialog!.Body!;
    }

    private void Confirm() =>
        _ui.Overlay.Dialog!.Buttons.Single(button => button.Result == GitGui.App.ViewModels.DialogViewModel.Confirmed).Command.Execute(null);
}
