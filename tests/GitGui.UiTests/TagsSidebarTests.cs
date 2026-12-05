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
}
