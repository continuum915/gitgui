using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The sidebar's STASHES section.</summary>
public sealed class StashListTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    // Tall enough that the section below branches, remotes and tags is in view.
    private static async Task<UiDriver> StartAsync(params GitStash[] stashes)
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 1180);
        ui.Ui.H.Stash.Add(stashes);
        ui.Ui.Stashes.Reload();
        await ui.UntilAsync(() => ui.Ui.Stashes.Count == stashes.Length && (stashes.Length > 0 || ui.Ui.Stashes.HasNote));
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Stashes_are_listed_newest_first_with_branch_age_and_backup_pill(string theme)
    {
        using var ui = await StartAsync(
            FakeStash.Make(GitStash.BackupMessage, branch: null, date: DateTimeOffset.Now.AddDays(-6)),
            FakeStash.Make("WIP on fix/rounding", branch: "fix/rounding", date: DateTimeOffset.Now.AddDays(-2)),
            FakeStash.Make("half-done audit log export", date: DateTimeOffset.Now.AddMinutes(-40)));

        Assert.Equal(
            ["Stash half-done audit log export", "Stash WIP on fix/rounding", $"Stash {GitStash.BackupMessage}"],
            ui.Window.GetVisualDescendants().OfType<Button>()
                .Select(AutomationProperties.GetName)
                .Where(name => name?.StartsWith("Stash ", StringComparison.Ordinal) == true));
        Assert.True(ui.Find<Button>("Stash half-done audit log export").IsEffectivelyVisible);
        Assert.Contains(ui.Window.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "backup" && block.IsEffectivelyVisible);
        ui.Render("stashes", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task No_stashes_says_so(string theme)
    {
        using var ui = await StartAsync();

        Assert.Contains(ui.Window.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "No stashes" && block.IsEffectivelyVisible);
        Assert.DoesNotContain(ui.Window.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "Stashes are not listed yet");
        ui.Render("stashes-none", Theme(theme));
    }
}
