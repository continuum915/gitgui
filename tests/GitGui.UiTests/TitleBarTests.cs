using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.Domain.App;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The app-drawn title bar over the extended client area.</summary>
public sealed class TitleBarTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_title_bar_names_the_repository_and_branch_and_is_a_native_drag_area(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);

        var bar = ui.Find<Border>("Title bar");
        Assert.Equal(34, bar.Bounds.Height);
        Assert.Equal(0, bar.Bounds.Y); // the client area extends into the title bar
        Assert.Equal(WindowDecorationsElementRole.TitleBar, WindowDecorationProperties.GetElementRole(bar));
        Assert.True(ui.Window.ExtendClientAreaToDecorationsHint);
        Assert.Equal(34, ui.Window.ExtendClientAreaTitleBarHeightHint);

        var icon = ui.Find<Viewbox>("App icon"); // the G-trace app icon, drawn as vectors
        Assert.Equal(16, icon.Bounds.Width);
        Assert.True(icon.IsEffectivelyVisible);

        Assert.Equal("ledger-service.limits", ui.Find<TextBlock>("Window title").Text);
        var branch = ui.Find<TextBlock>("Title branch");
        Assert.Equal("·  " + SampleRepository.Branch, string.Concat(branch.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)));
        Assert.Equal("ledger-service.limits · " + SampleRepository.Branch + " — Git GUI", ui.Window.Title);
        ui.Render("title-bar", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Without_a_repository_the_title_is_the_app_name_and_settings_stay_in_the_toolbar()
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = new AppState(null, []);
        });
        await ui.UntilAsync(() => ui.Ui.Bar.ShowsWelcome);

        Assert.Equal("Git GUI", ui.Window.Title);
        Assert.Equal("Git GUI", ui.Find<TextBlock>("Window title").Text);
        Assert.Empty(ui.FindAll<TextBlock>("Title branch"));
        await ui.ClickAsync("Settings"); // the theme setting's entry point
        Assert.True(ui.Find<ComboBox>("Theme").IsEffectivelyVisible);
    }
}
