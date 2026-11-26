using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The diff header's History and Blame buttons, a file row's menu and the palette's Files section, Dark and Light.</summary>
public sealed class FileHistoryEntryTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        FileHistoryTests.ArrangeHistory(ui.Ui.H.FileHistory);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        ui.Ui.Changes.SelectedStaged = ui.Ui.Changes.Staged.First(entry => entry.Path == FileHistoryTests.Path);
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_diff_header_has_history_and_blame_buttons_that_open_the_file_tab(string theme)
    {
        using var ui = await StartAsync();

        Assert.True(ui.Find<Button>("File history of AccountService.cs").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("Blame AccountService.cs").IsEffectivelyVisible);
        ui.Render("file-history-header-buttons", Theme(theme));

        await ui.ClickAsync("Blame AccountService.cs");
        await ui.UntilAsync(() => ui.Ui.Workspace.IsFile && ui.Ui.FileHistory.Rows.Count > 0);

        Assert.True(ui.Ui.Blame.Options.IsBlame);
        Assert.Equal(FileHistoryTests.Path, ui.Ui.FileHistory.Request?.Path);
        Assert.DoesNotContain(ui.FindAll<Button>("File history of AccountService.cs"), button => button.IsEffectivelyVisible);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_file_rows_menu_offers_file_history_and_blame(string theme)
    {
        using var ui = await StartAsync();
        var list = ui.Find<ListBox>("Staged changes");

        list.ContextMenu!.PlacementTarget = list.ContainerFromIndex(0);
        list.ContextMenu.Open(list);
        await ui.SettleAsync();
        Assert.True(list.ContextMenu.IsOpen);
        ui.Render("file-history-row-menu", Theme(theme));

        var history = ui.FindAll<MenuItem>("File history").Single();
        Assert.Equal(new FileHistoryRequest(FileHistoryTests.Path, FileHistoryStart.Head, FileHistoryView.Diff), history.CommandParameter);
        history.Command!.Execute(history.CommandParameter);
        list.ContextMenu.Close();
        await ui.UntilAsync(() => ui.Ui.Workspace.IsFile && ui.Ui.FileHistory.Rows.Count > 0);
        Assert.True(ui.Ui.Blame.Options.IsDiff);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_palette_lists_tracked_files_once_the_filter_has_text(string theme)
    {
        using var ui = await StartAsync();
        ui.Ui.H.FileHistory.Tracked.AddRange([
            "src/Ledger/Accounts/AccountService.cs", "src/Ledger/Accounts/TransferLimitPolicy.cs", "src/Ledger/Accounts/AccountStore.cs",
            "src/Ledger/Money/Rounding.cs", "tests/Ledger.Tests/TransferTests.cs", "README.md"]);

        await ui.PressAsync(Key.K, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.H.FileHistory.TrackedCalls > 0);
        await ui.SettleAsync();
        Assert.DoesNotContain(ui.Ui.Palette.Rows, row => row.Item.Section == PaletteFiles.Section);

        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "account");
        await ui.SettleAsync();

        Assert.Contains(ui.Ui.Palette.Rows, row => row.Label == "History: src/Ledger/Accounts/AccountService.cs");
        ui.Render("file-history-palette", Theme(theme));
        BindingErrors.AssertNone();
    }
}
