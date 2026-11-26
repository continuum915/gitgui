using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Identity;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>"Check connection" in the Identity panel, with a fake check (no network in tests).</summary>
public sealed class ConnectionCheckTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static readonly SavedIdentity Work = new("work", "Test User", "test@example.com", []);

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Checking_each_remote_shows_the_account_or_the_refusal_and_a_mismatch_callout(string theme)
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = git.State with { Identities = [Work] };
        });
        ui.Ui.H.Identity.Identity = ui.Ui.H.Identity.Identity with
        {
            Remotes =
            [
                .. ui.Ui.H.Identity.Identity.Remotes,
                FakeIdentity.Https("azure", "https://octocat@dev.azure.com/octocat/tools/_git/app", "manager", "someone@example.com"),
            ],
        };
        ui.Ui.Identity.Reload();
        await ui.Ui.Identity.WhenReadAsync();
        await ui.SettleAsync();
        await ui.ClickAsync("Repository identity: work · GitHub SSH");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
        await ui.SettleAsync();

        ui.Ui.H.Identity.Check = new ConnectionCheck(true, "octocat", "Authenticated as octocat");
        await ui.ClickAsync("Check connection of origin");
        await ui.UntilAsync(() => ui.FindAll<Control>("Connection of origin").Any());
        ui.Ui.H.Identity.Check = ConnectionCheck.Failed("dev.azure.com did not accept the sign-in.", "fatal: Authentication failed for 'https://dev.azure.com/octocat/tools/_git/app/'");
        await ui.ClickAsync("Check connection of azure");
        await ui.UntilAsync(() => ui.FindAll<Control>("Connection of azure").Any());
        await ui.SettleAsync();

        Assert.Equal(["origin", "azure"], ui.Ui.H.Identity.Checked);
        Assert.Contains(ui.FindAll<SelectableTextBlock>("Connection result"), text => text.Text == "Authenticated as octocat");
        Assert.Contains(ui.FindAll<SelectableTextBlock>("Connection result"), text => text.Text == "dev.azure.com did not accept the sign-in.");
        Assert.True(ui.Find<SelectableTextBlock>("Connection details").IsEffectivelyVisible);
        Assert.Contains(ui.Ui.Overlay.Dialog!.Callouts, callout => callout.Text == "origin accepted the key as octocat, but this repository commits as work.");
        ui.Render("identity-check", Theme(theme));
        BindingErrors.AssertNone();
    }
}
