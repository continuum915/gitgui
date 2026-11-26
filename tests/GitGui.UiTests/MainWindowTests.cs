using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

public sealed class MainWindowTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Window_without_a_repository_renders_without_binding_errors(string theme)
    {
        using var ui = await UiDriver.StartAsync();

        var png = ui.Render("no-repository", Theme(theme));

        Assert.True(new FileInfo(png).Length > 0);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Window_with_the_sample_repository_renders_without_binding_errors(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount && ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);

        ui.Render("changes", Theme(theme));

        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Clicking_history_shows_the_commit_list()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);

        await ui.ClickAsync("Show history");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count == SampleRepository.CommitCount);

        Assert.True(ui.Ui.History.IsActive);
        Assert.True(ui.Find<ListBox>("Commits").IsEffectivelyVisible);
        ui.Render("history", ThemeVariant.Light);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Typed_text_reaches_the_commit_summary()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);

        await ui.TypeAsync(ui.Find<TextBox>("Commit summary"), "Validate limits");

        Assert.Equal("Validate limits", ui.Ui.Commit.Summary);
    }

    [AvaloniaFact]
    public async Task F5_refreshes_the_status()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        var before = ui.Git.StatusCalls.Count;

        await ui.PressAsync(Key.F5);
        await ui.UntilAsync(() => ui.Git.StatusCalls.Count > before);

        Assert.True(ui.Git.StatusCalls.Count > before);
    }
}
