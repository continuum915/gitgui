using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;
using GitGui.App.Views;
using GitGui.Domain.Identity;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The status bar chip and the read-only Identity panel it opens.</summary>
public sealed class IdentityTests
{
    private const string Chip = "Repository identity: hubot · GitHub SSH";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    // A common case: author in the repository, origin through a GitHub host alias, a second remote on Azure DevOps.
    private static readonly RepositoryIdentity TwoRemotes = new(
        new GitAuthor(FakeIdentity.Local("hubot"), FakeIdentity.Local("hubot@users.noreply.example.com")),
        [
            FakeIdentity.Ssh("origin", "git@github.com-hubot:hubot/orders-api.git", "github.com-hubot", "ssh.github.com", 443, "~/.ssh/id_ed25519_hubot"),
            FakeIdentity.Https("azure", "https://contoso@dev.azure.com/contoso/tools/_git/orders-api", "manager", "someone@example.com"),
        ],
        FakeIdentity.GitSsh);

    private static async Task<UiDriver> StartAsync(RepositoryIdentity identity)
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        ui.Ui.H.Identity.Identity = identity;
        ui.Ui.Identity.Reload();
        await ui.Ui.Identity.WhenReadAsync();
        await ui.SettleAsync();
        return ui;
    }

    private static Rect InWindow(Control control, UiDriver ui) => new(control.TranslatePoint(default, ui.Window)!.Value, control.Bounds.Size);

    [AvaloniaFact]
    public async Task The_chip_sits_after_the_remote_in_the_status_bar_and_names_the_identity()
    {
        using var ui = await StartAsync(TwoRemotes);

        var chip = ui.Find<Button>(Chip);
        var remote = ui.Find<TextBlock>("Remote");
        Assert.True(chip.IsEffectivelyVisible);
        Assert.True(InWindow(chip, ui).X > InWindow(remote, ui).Right, "the chip follows Remote");
        Assert.True(ui.Window.GetVisualDescendants().OfType<StatusBarView>().Single().IsVisualAncestorOf(chip));
        Assert.Equal("hubot · GitHub SSH", ui.Find<TextBlock>("Identity").Text);
        Assert.Equal("Commits as hubot <hubot@users.noreply.example.com> · 2 remotes. Click for details.", ToolTip.GetTip(chip));
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Clicking_the_chip_opens_the_panel_with_an_ssh_and_an_https_remote(string theme)
    {
        using var ui = await StartAsync(TwoRemotes);

        await ui.ClickAsync(Chip);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
        await ui.SettleAsync();

        Assert.True(ui.Find<Control>("Identity of remote origin").IsEffectivelyVisible);
        Assert.True(ui.Find<Control>("Identity of remote azure").IsEffectivelyVisible);
        Assert.Contains(ui.FindAll<SelectableTextBlock>("Connects to value"), text => text.Text == "git@ssh.github.com:443");
        Assert.Contains(ui.FindAll<SelectableTextBlock>("Stored login value"), text => text.Text == "someone@example.com");
        Assert.Contains(ui.FindAll<SelectableTextBlock>("Key file value"), text => text.Text == "~/.ssh/id_ed25519_hubot");
        ui.Render("identity-panel", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Enter_on_the_focused_chip_opens_the_panel_and_esc_closes_it()
    {
        using var ui = await StartAsync(TwoRemotes);
        ui.Find<Button>(Chip).Focus();
        await ui.SettleAsync();

        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is IdentityPanelViewModel);

        await ui.PressAsync(Key.Escape);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is null);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_repository_without_a_remote_says_so_and_the_chip_shows_no_remote(string theme)
    {
        using var ui = await StartAsync(new RepositoryIdentity(
            new GitAuthor(FakeIdentity.Global("octocat"), null), [], null));

        Assert.Equal("octocat · no remote", ui.Find<TextBlock>("Identity").Text);
        await ui.ClickAsync("Repository identity: octocat · no remote");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
        await ui.SettleAsync();

        Assert.True(ui.Find<TextBlock>("No remote").IsEffectivelyVisible);
        Assert.Contains(ui.FindAll<SelectableTextBlock>("Email value"), text => text.Text == "Not set");
        ui.Render("identity-panel-no-remote", Theme(theme));
    }

    [AvaloniaFact]
    public async Task At_the_narrowest_window_the_chip_and_the_status_bar_still_fit()
    {
        using var ui = await StartAsync(TwoRemotes);
        ui.Window.Width = 900;
        await ui.SettleAsync();

        var chip = InWindow(ui.Find<Button>(Chip), ui);
        Assert.True(chip.Right <= ui.Window.Bounds.Width, $"chip ends at {chip.Right}");
        Assert.True(chip.X > InWindow(ui.Find<TextBlock>("Change summary"), ui).Right, "the chip does not cover the change summary");
        ui.Render("identity-chip-narrow", ThemeVariant.Dark);
    }
}
