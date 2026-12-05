using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;
using GitGui.Domain.Identity;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Settings → Identities with suggestions and the editor, and the mismatch callout.</summary>
public sealed class SavedIdentitiesTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    // The sample repository commits as test@example.com and pushes to origin through the github.com alias.
    private static readonly SavedIdentity Work = new("work", "Test User", "test@example.com", [new IdentityRoute("GitHub", "github.com-work", null)]);

    private static readonly SavedIdentity Personal = new("personal", "Me", "me@example.com",
        [new IdentityRoute("GitHub", "github.com", null), new IdentityRoute("Azure DevOps", null, "me")]);

    private static Task<UiDriver> StartAsync(params SavedIdentity[] saved) =>
        UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = git.State with { Identities = saved };
        });

    private static async Task OpenIdentitiesFromSettingsAsync(UiDriver ui)
    {
        await ui.ClickAsync("Settings");
        await ui.SettleAsync();
        await ui.ClickAsync("Identities…");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is SettingsBody { IsIdentities: true, Identities.IsDetecting: false });
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Settings_opens_identities_which_offers_what_it_found_and_a_review_saves_it(string theme)
    {
        using var ui = await StartAsync();
        ui.Ui.H.SshConfig.Hosts.Add(new SshConfigHost("github.com", ["~/.ssh/id_ed25519_github"]));
        ui.Ui.H.SshConfig.Hosts.Add(new SshConfigHost("github.com-hubot", ["~/.ssh/id_ed25519_hubot"]));

        await OpenIdentitiesFromSettingsAsync(ui);

        Assert.True(ui.Find<Control>("Suggested identity Test User").IsEffectivelyVisible);
        Assert.True(ui.Find<Control>("Suggested identity hubot").IsEffectivelyVisible);
        ui.Render("identities-suggestions", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync("Review Test User");
        await ui.SettleAsync();
        Assert.Equal("test@example.com", ui.Find<TextBox>("Author email").Text);
        Assert.Equal("github.com", ui.Find<TextBox>("SSH host alias").Text);
        ui.Find<TextBox>("Identity label").Text = "";
        await ui.TypeAsync(ui.Find<TextBox>("Identity label"), "work");
        ui.Render("identities-editor", Theme(theme));

        await ui.ClickAsync("Save identity");
        await ui.UntilAsync(() => ui.FindAll<Control>("Saved identity work").Any());
        await ui.UntilAsync(() => ui.Ui.Identity.Text.StartsWith("work ·", StringComparison.Ordinal));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_refused_identity_shows_why_under_the_editor()
    {
        using var ui = await StartAsync(Work);
        await OpenIdentitiesFromSettingsAsync(ui);

        await ui.ClickAsync("Add identity");
        await ui.SettleAsync();
        await ui.TypeAsync(ui.Find<TextBox>("Identity label"), "Work");
        await ui.ClickAsync("Save identity");
        await ui.SettleAsync();

        Assert.Equal("There is already an identity called Work.", ui.Find<TextBlock>("Identity problem").Text);
        await ui.ClickAsync("Back to identities");
        await ui.SettleAsync();
        Assert.True(ui.Find<Control>("Saved identity work").IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_panel_warns_when_the_author_and_origin_belong_to_different_identities(string theme)
    {
        using var ui = await StartAsync(Work, Personal);
        ui.Ui.Identity.Reload();
        await ui.Ui.Identity.WhenReadAsync();
        await ui.SettleAsync();

        Assert.True(ui.Find<Control>("Identity mismatch").IsEffectivelyVisible);
        await ui.ClickAsync("Repository identity: work · GitHub SSH");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
        await ui.SettleAsync();

        Assert.Contains(ui.Window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Commits are authored as work, but origin pushes with the key for personal.");
        Assert.Contains(ui.FindAll<SelectableTextBlock>("Saved identity value"), text => text.Text == "personal");
        ui.Render("identity-mismatch", Theme(theme));
        BindingErrors.AssertNone();
    }
}
