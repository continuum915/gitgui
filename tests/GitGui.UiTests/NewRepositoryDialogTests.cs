using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>New repository… from the repository menu and the empty window.</summary>
public sealed class NewRepositoryDialogTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task New_repository_from_the_menu_creates_and_opens_it(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);

        await ui.ClickAsync("Repository");
        await ui.ClickAsync("New repository…");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: NewRepositoryForm });
        await ui.SettleAsync();
        Assert.False(ui.Find<Button>("Create").IsEffectivelyEnabled);
        await ui.TypeAsync(ui.Find<TextBox>("Folder name"), "budget");
        Assert.True(ui.Find<Button>("Create").IsEffectivelyEnabled);
        ui.Render("new-repository-dialog", Theme(theme));
        BindingErrors.AssertNone();

        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == @"C:\src\budget");

        Assert.Equal([(@"C:\src\budget", "main")], ui.Ui.H.Create.InitCalls);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == "Created budget · make a first commit");
    }

    [AvaloniaFact]
    public async Task The_empty_window_offers_new_repository()
    {
        using var ui = await UiDriver.StartAsync(git => git.State = GitGui.Domain.App.AppState.Empty);
        await ui.UntilAsync(() => ui.Ui.Bar.ShowsWelcome);

        await ui.ClickAsync("Create a new repository");

        Assert.IsType<NewRepositoryForm>(ui.Ui.Overlay.Dialog?.Body);
    }
}
