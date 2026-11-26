using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The sidebar's REMOTES rows and the palette's remote branches check the branch out.</summary>
public sealed class RemoteCheckoutSidebarTests
{
    private const string Fx = "origin/" + SampleRepository.RemoteOnly;

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.AddRepository(@"C:\src\ledger-service", SampleRepository.Status());
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.SidebarLists.Remotes.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Hovering_a_remote_row_shows_a_live_check_out_button_that_checks_it_out(string theme)
    {
        using var ui = await StartAsync();

        await ui.HoverAsync(ui.Find<Button>(Fx));
        var button = ui.Find<Button>($"Check out {Fx}");
        Assert.True(button.IsEffectivelyEnabled);
        Assert.DoesNotContain("placeholder", button.Classes);
        ui.Render("sidebar-remote-hover", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync(button);
        await ui.UntilAsync(() => ui.Git.CheckOutRemoteCalls.Count == 1);
        Assert.Equal((SampleRepository.RemoteOnly, Fx), ui.Git.CheckOutRemoteCalls[0]);
    }

    [AvaloniaFact]
    public async Task Clicking_a_tracked_remote_row_switches_to_its_local_branch()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("origin/main"); // tracked by main, which is checked out in another worktree
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == @"C:\src\ledger-service");

        Assert.Empty(ui.Git.CheckOutRemoteCalls);
    }

    [AvaloniaFact]
    public async Task Enter_on_a_remote_branch_in_the_palette_checks_it_out()
    {
        using var ui = await StartAsync();
        await ui.PressAsync(Key.K, RawInputModifiers.Control);

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "fx-rates");
        await ui.UntilAsync(() => ui.Ui.Palette.Rows.Any(row => row.Label == Fx));
        Assert.Equal(Fx, ui.Ui.Palette.Rows.Single(row => row.IsHighlighted).Label);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Git.CheckOutRemoteCalls.Count == 1);

        Assert.False(ui.Ui.Palette.IsOpen);
        Assert.Equal((SampleRepository.RemoteOnly, Fx), ui.Git.CheckOutRemoteCalls[0]);
    }
}
