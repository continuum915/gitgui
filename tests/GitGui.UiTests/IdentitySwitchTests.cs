using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Identity;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The switch dialog from the panel, its change list, the no-remote case, and the toast and chip after Apply.</summary>
public sealed class IdentitySwitchTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static readonly SavedIdentity Hubot = new("hubot", "hubot", "c915@users.noreply.example.com",
        [new IdentityRoute("GitHub", "github.com-hubot", null), new IdentityRoute("Azure DevOps", null, "octocat")]);

    private static async Task<UiDriver> StartAsync(bool withRemote = true)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = git.State with { Identities = [Hubot] };
        });
        if (!withRemote)
        {
            ui.Ui.H.Identity.Identity = ui.Ui.H.Identity.Identity with { Remotes = [] };
        }

        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        ui.Ui.Identity.Reload();
        await ui.Ui.Identity.WhenReadAsync();
        await ui.SettleAsync();
        return ui;
    }

    private static async Task OpenSwitchFromPanelAsync(UiDriver ui, string chip)
    {
        await ui.ClickAsync(chip);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
        await ui.SettleAsync();
        await ui.ClickAsync("Switch identity…");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is IdentitySwitchForm);
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_panel_opens_the_switch_which_lists_the_changes_and_apply_switches(string theme)
    {
        using var ui = await StartAsync();
        await OpenSwitchFromPanelAsync(ui, "Repository identity: Test User · GitHub SSH");

        Assert.True(ui.Find<Control>("Change user.email").IsEffectivelyVisible);
        Assert.True(ui.Find<Control>("Change origin").IsEffectivelyVisible);
        Assert.Contains("git remote set-url origin git@github.com-hubot:example/ledger-service.git", ui.Find<SelectableTextBlock>("Switch commands").Text);
        ui.Render("identity-switch", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync("Apply");

        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == "ledger-service.limits now commits and pushes as hubot");
        await ui.UntilAsync(() => ui.FindAll<Button>("Repository identity: hubot · GitHub SSH").Any());
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Without_a_remote_the_dialog_shows_the_url_forms_to_use(string theme)
    {
        using var ui = await StartAsync(withRemote: false);
        await OpenSwitchFromPanelAsync(ui, "Repository identity: Test User · no remote");

        Assert.Equal("git@github.com-hubot:<owner>/<repo>.git", ui.Find<SelectableTextBlock>("GitHub URL form").Text);
        Assert.True(ui.Find<Button>("Copy the GitHub URL form").IsEffectivelyVisible);
        Assert.Empty(ui.FindAll<Control>("Change origin"));
        ui.Render("identity-switch-no-remote", Theme(theme));
        BindingErrors.AssertNone();
    }
}
