using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The sidebar's TAGS section.</summary>
public sealed class TagsSidebarTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Tags_are_listed_newest_first_with_the_annotated_marker_and_fold(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        ui.Ui.H.Tags.Tags.AddRange([
            new GitTag("v2.1.0", "9f3c2a1b7e6d5c4b3a291807f6e5d4c3b2a19080", true, DateTimeOffset.Now),
            new GitTag("v2.0.0", "1a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d", false, DateTimeOffset.Now.AddDays(-30))]);
        ui.Ui.SidebarLists.Tags.Reload();
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Tags.Count == 2);
        await ui.SettleAsync();

        Assert.True(ui.Find<Button>("Tag v2.1.0").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("Tag v2.0.0").IsEffectivelyVisible);
        ui.Render("sidebar-tags", Theme(theme));

        await ui.ClickAsync("Hide the tags");
        await ui.SettleAsync();
        Assert.False(ui.Ui.SidebarLists.Tags.IsExpanded);
        Assert.DoesNotContain(ui.Window.GetVisualDescendants().OfType<Button>(), button => Avalonia.Automation.AutomationProperties.GetName(button) == "Tag v2.1.0" && button.IsEffectivelyVisible);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task No_tags_says_so()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Tags.HasNote);

        Assert.Equal("No tags", ui.Find<TextBlock>("Tags note").Text);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Create_tag_from_a_history_commit_shows_the_command_and_adds_the_tag(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        ui.Ui.Workspace.ShowHistoryCommand.Execute(null);
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);
        ui.Ui.History.SelectedCommit = ui.Ui.History.Commits[0];
        await ui.SettleAsync();
        Assert.True(ui.Find<Button>("Create tag on this commit").IsEffectivelyVisible);

        await ui.ClickAsync("Create tag on this commit");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is App.ViewModels.TagCreateForm);
        ui.Find<TextBox>("Tag name").Text = "v2.2.0";
        ui.Find<TextBox>("Tag message").Text = "Transfer limits";
        await ui.SettleAsync();
        Assert.StartsWith("git tag -a v2.2.0 -m \"Transfer limits\"", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("tag-create", Theme(theme));

        await ui.ClickAsync("Create tag");
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Tags.Count == 1);
        Assert.Equal("v2.2.0", ui.Ui.SidebarLists.Tags.Rows[0].Name);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Delete_tag_shows_where_it_is_and_warns_before_deleting_on_origin(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        ui.Ui.H.Tags.Tags.Add(new GitTag("v2.1.0", "9f3c2a1b7e6d5c4b3a291807f6e5d4c3b2a19080", true, DateTimeOffset.Now));
        ui.Ui.H.Tags.OnRemote.Add("v2.1.0");
        ui.Ui.SidebarLists.Tags.Reload();
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Tags.Count == 1);

        ui.Ui.SidebarLists.Tags.Delete.DeleteCommand.Execute(ui.Ui.SidebarLists.Tags.Rows[0]);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is App.ViewModels.TagDeleteForm { IsChecking: false });
        await ui.SettleAsync();
        await ui.ClickAsync("Delete on remote");
        await ui.SettleAsync();

        Assert.Equal("git push --delete origin refs/tags/v2.1.0\ngit tag -d v2.1.0", ui.Ui.Overlay.Dialog!.Command);
        Assert.Single(ui.Ui.Overlay.Dialog.Callouts);
        ui.Render("tag-delete", Theme(theme));

        await ui.ClickAsync("Delete tag");
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Tags.Count == 0);
        Assert.Single(ui.Ui.H.Tags.DeletedOnRemote);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Check_out_a_tag_explains_detached_head_and_offers_a_branch(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        ui.Ui.H.Tags.Tags.Add(new GitTag("v2.1.0", "9f3c2a1b7e6d5c4b3a291807f6e5d4c3b2a19080", true, DateTimeOffset.Now));
        ui.Ui.SidebarLists.Tags.Reload();
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Tags.Count == 1);

        ui.Ui.SidebarLists.Tags.CheckOut.CheckOutCommand.Execute(ui.Ui.SidebarLists.Tags.Rows[0]);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Title == "Check out v2.1.0");
        await ui.SettleAsync();
        ui.Render("tag-check-out", Theme(theme));

        await ui.ClickAsync("Check out detached");
        await ui.UntilAsync(() => ui.Ui.H.Tags.CheckedOut.Count == 1);
        BindingErrors.AssertNone();
    }
}
