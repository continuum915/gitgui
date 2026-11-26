using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The repository menu lists the open clone's worktrees.</summary>
public sealed class RepositoryMenuGroupTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_menu_lists_the_clones_worktrees_and_opens_one(string theme)
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.AddRepository(@"C:\src\ledger-service.rounding", SampleRepository.Status());
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.Worktrees.Rows.Count == 3);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);

        await ui.ClickAsync("Repository");
        await ui.UntilAsync(() => ui.Ui.Picker.Lists.Recents.Count == 1); // ledger-web, another clone
        await ui.SettleAsync();
        Assert.Equal("ledger-service", ui.Find<TextBlock>("Menu clone name").Text);
        Assert.True(ui.Find<Button>("Menu worktree rounding").IsEffectivelyVisible);
        ui.Render("repository-menu-worktrees", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync("Menu worktree rounding");

        Assert.False(ui.Ui.Picker.IsOpen);
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == @"C:\src\ledger-service.rounding");
    }
}
