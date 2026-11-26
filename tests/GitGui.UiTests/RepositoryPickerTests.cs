using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The toolbar repository picker, the "Open repository" dialog, and the empty states.</summary>
public sealed class RepositoryPickerTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static void ArrangeTwoRepositories(FakeGit git)
    {
        SampleRepository.Arrange(git);
        git.AddRepository(SampleRepository.Other, SampleRepository.Status());
    }

    private static async Task<UiDriver> StartWithSampleAsync()
    {
        var ui = await UiDriver.StartAsync(ArrangeTwoRepositories);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Clicking_the_repository_button_opens_the_picker_with_recents(string theme)
    {
        using var ui = await StartWithSampleAsync();

        await ui.ClickAsync("Repository");

        Assert.True(ui.Ui.Picker.IsOpen);
        Assert.NotNull(ui.Find<Button>("ledger-web"));
        Assert.Empty(ui.FindAll<Button>("ledger-service.limits")); // the open repository is the header, not a recent row
        Assert.True(ui.Find<Button>("Add worktree to this repository").IsEffectivelyEnabled);
        ui.Render("repository-picker", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Escape_or_an_outside_click_closes_the_picker()
    {
        using var ui = await StartWithSampleAsync();

        await ui.ClickAsync("Repository");
        await ui.PressAsync(Key.Escape);
        Assert.False(ui.Ui.Picker.IsOpen);

        // An outside click only dismisses the popup (it is not passed through); the next click acts.
        await ui.ClickAsync("Repository");
        await ui.ClickAsync("Branches");
        Assert.False(ui.Ui.Picker.IsOpen);
        await ui.ClickAsync("Branches");
        Assert.True(ui.Ui.Branches.IsOpen);
    }

    [AvaloniaFact]
    public async Task Choosing_a_recent_repository_opens_it()
    {
        using var ui = await StartWithSampleAsync();
        await ui.ClickAsync("Repository");

        // The driver cannot click inside a popup; run the row's command, as its click does.
        ui.Ui.Picker.OpenRecentCommand.Execute(ui.Ui.Picker.Lists.Recents.Single());
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == SampleRepository.Other);

        Assert.False(ui.Ui.Picker.IsOpen);
        Assert.Equal("ledger-web", ui.Ui.Bar.RepositoryName);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Without_a_repository_the_welcome_state_opens_one_through_the_dialog(string theme)
    {
        using var ui = await UiDriver.StartAsync(git => git.AddRepository(SampleRepository.Root, SampleRepository.Status()));
        Assert.True(ui.Find<Border>("No repository open").IsEffectivelyVisible);

        await ui.ClickAsync("Open a repository");
        Assert.True(ui.Ui.Overlay.IsOpen);
        await ui.TypeAsync(ui.Find<TextBox>("Repository path"), SampleRepository.Root);
        ui.Render("open-repository-dialog", Theme(theme));
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == SampleRepository.Root);

        Assert.False(ui.Ui.Overlay.IsOpen);
        Assert.Empty(ui.FindAll<Border>("No repository open"));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_failed_open_from_the_dialog_shows_an_error_toast()
    {
        using var ui = await StartWithSampleAsync();
        await ui.ClickAsync("Repository");

        ui.Ui.Picker.ShowOpenDialogCommand.Execute(null); // the footer row's command
        await ui.SettleAsync();
        Assert.False(ui.Ui.Picker.IsOpen);
        var box = ui.Find<TextBox>("Repository path");
        box.Text = @"C:\src\not-a-repository";
        await ui.ClickAsync("Open");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.IsError == true);

        Assert.Contains("not-a-repository", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal(SampleRepository.Root, ui.Ui.Bar.ActiveRoot);
        ui.Render("open-failed", ThemeVariant.Dark);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Missing_git_shows_its_own_state_with_details_and_disables_the_toolbar(string theme)
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.ResolveFailure = new InvalidOperationException("Git could not be resolved from bundled, configured, or discovered system locations.");
        });
        await ui.UntilAsync(() => ui.Ui.Bar.IsGitMissing);

        Assert.True(ui.Find<Border>("Git missing").IsEffectivelyVisible);
        Assert.False(ui.Find<Button>("Repository").IsEffectivelyEnabled);
        Assert.False(ui.Find<Button>("Fetch").IsEffectivelyEnabled);
        ui.Render("git-missing", Theme(theme));

        ui.Git.ResolveFailure = null;
        await ui.ClickAsync("Check again");
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == SampleRepository.Root);
        Assert.Empty(ui.FindAll<Border>("Git missing"));
        BindingErrors.AssertNone();
    }
}
