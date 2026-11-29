using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Clone repository… from the repository menu, its dialog, progress in the status bar, and Cancel.</summary>
public sealed class CloneDialogTests
{
    private const string Url = "https://github.com/acme/ledger.git";
    private const string Target = @"C:\src\ledger";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> OpenDialogAsync(Action<GitGui.UnitTests.Support.FakeCreate>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        arrange?.Invoke(ui.Ui.H.Create);
        await ui.ClickAsync("Repository");
        await ui.ClickAsync("Clone repository…");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: CloneForm });
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Clone_from_the_menu_fills_the_folder_from_the_url_and_opens_the_clone(string theme)
    {
        using var ui = await OpenDialogAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Repository URL"), Url);
        Assert.Equal("ledger", ui.Find<TextBox>("Folder name").Text);
        Assert.Equal(@"C:\src", ui.Find<TextBox>("Location").Text);
        Assert.True(ui.Find<Button>("Clone").IsEffectivelyEnabled);
        ui.Render("clone-dialog", Theme(theme));
        BindingErrors.AssertNone();

        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == Target);

        Assert.Equal([(Url, Target)], ui.Ui.H.Create.CloneCalls);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == "Cloned ledger · on main");
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Browse_lists_the_accounts_repositories_and_choosing_one_clones_it_over_the_identitys_ssh_alias(string theme)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = git.State with { Identities = [new("continuum", "continuum915", "continuum915@users.noreply.github.com", [new("GitHub", "github.com-continuum", null)])] };
        });
        using var _ = ui;
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        ui.Ui.H.Identity.Check = new GitGui.Domain.Identity.ConnectionCheck(true, "continuum915", "Authenticated as continuum915");
        await ui.ClickAsync("Repository");
        await ui.ClickAsync("Clone repository…");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: CloneForm });
        Assert.Empty(ui.Ui.H.HostingApi.Tokens); // nothing is read until Browse opens

        await ui.ClickAsync("Browse my repositories");
        await ui.UntilAsync(() => ui.Find<TextBlock>("Repository count").Text == "4 repositories");
        var list = ui.Find<ListBox>("Repositories");
        await ui.HoverAsync(list); // away from the toggle, so its tooltip is not in the picture
        ui.Render("clone-browse", Theme(theme));

        await ui.ClickAsync(list.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.DataContext is RemoteRepositoryRow { FullName: "continuum915/ledger" }));

        Assert.Equal("git@github.com-continuum:continuum915/ledger.git", ui.Find<TextBox>("Repository URL").Text);
        Assert.Equal("ledger", ui.Find<TextBox>("Folder name").Text);
        BindingErrors.AssertNone();
        await ui.ClickAsync("Clone");
        await ui.UntilAsync(() => ui.Ui.H.Create.CloneCalls.Count == 1);
        Assert.Equal(("git@github.com-continuum:continuum915/ledger.git", Target), ui.Ui.H.Create.CloneCalls[0]);
    }

    [AvaloniaFact]
    public async Task With_no_saved_identity_browse_offers_the_detected_account_and_saving_it_keeps_the_list()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        using var _ = ui;
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        ui.Ui.H.SshConfig.Hosts.Add(new GitGui.Domain.Identity.SshConfigHost("github.com", ["~/.ssh/id_ed25519"])); // the sample repository pushes through it
        ui.Ui.H.Identity.Check = new GitGui.Domain.Identity.ConnectionCheck(true, "continuum915", "Authenticated as continuum915");
        await ui.ClickAsync("Repository");
        await ui.ClickAsync("Clone repository…");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: CloneForm });

        await ui.ClickAsync("Browse my repositories");
        await ui.UntilAsync(() => ui.FindAll<TextBlock>("Repository count").SingleOrDefault()?.Text == "4 repositories");

        Assert.StartsWith("Test User (detected) · ", Assert.IsType<GitGui.Domain.Hosting.HostingAccount>(ui.Find<ComboBox>("Account").SelectedItem).Description);
        await ui.HoverAsync(ui.Find<ListBox>("Repositories"));
        ui.Render("clone-browse-detected", ThemeVariant.Dark);

        await ui.ClickAsync("Save identity");
        await ui.UntilAsync(() => ui.FindAll<TextBlock>("Save identity result").SingleOrDefault()?.Text == "Saved Test User as an identity.");

        Assert.Empty(ui.FindAll<Button>("Save identity"));
        Assert.Equal("Test User", Assert.Single(ui.Ui.H.SavedIdentities.Identities).Label);
        Assert.Equal("4 repositories", ui.Find<TextBlock>("Repository count").Text);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task An_azure_devops_project_page_shows_the_clone_url_to_use_and_the_button_takes_it(string theme)
    {
        using var ui = await OpenDialogAsync();
        Assert.Empty(ui.FindAll<Control>("Clone URL hint"));

        await ui.TypeAsync(ui.Find<TextBox>("Repository URL"), "https://dev.azure.com/octocat/Modeler");
        Assert.True(ui.Find<Control>("Clone URL hint").IsEffectivelyVisible);
        ui.Render("clone-dialog-azure-hint", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync("Use the suggested clone URL");

        Assert.Equal("https://dev.azure.com/octocat/Modeler/_git/Modeler", ui.Find<TextBox>("Repository URL").Text);
        Assert.Empty(ui.FindAll<Control>("Clone URL hint"));
        Assert.Equal("Modeler", ui.Find<TextBox>("Folder name").Text);
    }

    [AvaloniaFact]
    public async Task A_folder_that_is_not_empty_disables_clone_and_says_why()
    {
        using var ui = await OpenDialogAsync(create => create.Targets[Target] = CreateTargetState.NotEmpty);

        await ui.TypeAsync(ui.Find<TextBox>("Repository URL"), Url);

        Assert.False(ui.Find<Button>("Clone").IsEffectivelyEnabled);
        Assert.Equal($"{Target} already exists and is not empty.", ui.Find<TextBlock>("Clone problem").Text);
        await ui.PressAsync(Key.Enter);
        Assert.Empty(ui.Ui.H.Create.CloneCalls);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_status_bar_shows_progress_and_cancel_stops_the_clone(string theme)
    {
        var gate = new TaskCompletionSource();
        using var ui = await OpenDialogAsync(create => create.CloneHook = async (progress, token) =>
        {
            progress?.Report(new GitProgress("Receiving objects", 42));
            await gate.Task.WaitAsync(token);
        });

        await ui.TypeAsync(ui.Find<TextBox>("Repository URL"), Url);
        await ui.ClickAsync("Clone");
        await ui.UntilAsync(() => ui.Find<TextBlock>("Running operation").Text == "Cloning ledger · Receiving objects 42%");
        ui.Render("clone-progress", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync("Cancel");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == "Cloning ledger was cancelled. Nothing was left on disk.");
        Assert.Equal(SampleRepository.Root, ui.Ui.Bar.ActiveRoot);
    }

    [AvaloniaFact]
    public async Task The_empty_window_offers_clone()
    {
        using var ui = await UiDriver.StartAsync(git => git.State = GitGui.Domain.App.AppState.Empty);
        await ui.UntilAsync(() => ui.Ui.Bar.ShowsWelcome);

        await ui.ClickAsync("Clone a repository");

        Assert.IsType<CloneForm>(ui.Ui.Overlay.Dialog?.Body);
    }
}
