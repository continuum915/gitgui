using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>Ignore… from the Changes list's menu: the dialog, its choices, and what it writes.</summary>
public sealed class IgnoreDialogTests
{
    private const string Today = "logs/today.log";
    private const string Yesterday = "logs/yesterday.log";
    private const string Settings = "src/Ledger/appsettings.Development.json";

    private static void Arrange(FakeGit git)
    {
        SampleRepository.Arrange(git);
        var status = SampleRepository.Status();
        git.Statuses[SampleRepository.Root] = status with
        {
            Files = [.. status.Files, new(Today, null, GitFileState.Untracked, GitFileState.Untracked, false), new(Yesterday, null, GitFileState.Untracked, GitFileState.Untracked, false)]
        };
    }

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount + 2);
        return ui;
    }

    private static ListBoxItem Row(UiDriver ui, string path) =>
        ui.Find<ListBox>("Unstaged changes").GetVisualDescendants().OfType<ListBoxItem>()
            .Single(item => item.DataContext is ChangeEntryViewModel entry && entry.Path == path);

    private static async Task OpenMenuAsync(UiDriver ui, params string[] paths)
    {
        await ui.ClickAsync(Row(ui, paths[0]));
        foreach (var path in paths[1..])
        {
            await ui.ClickAsync(Row(ui, path), RawInputModifiers.Control);
        }

        await ui.ClickAsync(Row(ui, paths[^1]), RawInputModifiers.None, MouseButton.Right);
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task Ignoring_two_logs_by_extension_writes_one_line_to_gitignore(string theme)
    {
        using var ui = await StartAsync();
        await OpenMenuAsync(ui, Today, Yesterday);
        Assert.True(ui.Find<MenuItem>("Ignore").IsEffectivelyEnabled);

        await ui.ClickAsync(ui.Find<MenuItem>("Ignore"));
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is DialogViewModel { Body: IgnoreForm });
        await ui.ClickAsync("Every .log file");
        await ui.SettleAsync();
        ui.Render("ignore-dialog", theme == "Dark" ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light);

        var form = (IgnoreForm)((DialogViewModel)ui.Ui.Overlay.Dialog!).Body!;
        Assert.Equal(["*.log"], form.Lines);
        Assert.True(form.ShowsShareNote);
        await ui.ClickAsync(ui.Find<Button>("Ignore"));
        await ui.UntilAsync(() => ui.Ui.H.Ignores.AppendCalls.Count == 1);

        Assert.Equal(IgnoreDestination.Repository, ui.Ui.H.Ignores.AppendCalls[0].Destination);
        Assert.Equal(["*.log"], ui.Ui.H.Ignores.AppendCalls[0].Lines);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Ignore_is_off_while_a_tracked_file_is_selected()
    {
        using var ui = await StartAsync();
        await OpenMenuAsync(ui, Today, Settings);

        var item = ui.Find<MenuItem>("Ignore");
        Assert.False(item.IsEffectivelyEnabled);
        Assert.Equal("Only untracked files can be ignored. Git keeps tracking a file it already tracks.", ToolTip.GetTip(item));
    }
}
