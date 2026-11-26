using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.Views;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The Layout A shell (toolbar, sidebar, middle and main panes, status bar).</summary>
public sealed class ShellLayoutTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartSampleAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task History_mode_renders_in_the_new_shell(string theme)
    {
        using var ui = await StartSampleAsync();

        await ui.ClickAsync("Show history");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count == SampleRepository.CommitCount);
        ui.Ui.History.SelectedCommit = ui.Ui.History.Commits[0];
        await ui.UntilAsync(() => ui.Ui.History.Details.Files.Count > 0);
        ui.Ui.History.Details.SelectedFile = ui.Ui.History.Details.Files[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);

        ui.Render("history", Theme(theme));

        Assert.True(ui.Find<ListBox>("Commits").IsEffectivelyVisible);
        Assert.Empty(ui.FindAll<ListBox>("Staged changes"));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task The_sidebar_switches_modes_and_ctrl_b_hides_it()
    {
        using var ui = await StartSampleAsync();

        await ui.ClickAsync("History view");
        Assert.True(ui.Ui.Workspace.IsHistory);

        await ui.ClickAsync("Changes view");
        Assert.True(ui.Ui.Workspace.IsChanges);

        await ui.PressAsync(Key.B, RawInputModifiers.Control);
        Assert.False(ui.Ui.Sidebar.IsVisible);
        Assert.Empty(ui.FindAll<Button>("History view"));

        await ui.ClickAsync("Toggle sidebar");
        Assert.True(ui.Ui.Sidebar.IsVisible);
    }

    [AvaloniaFact]
    public async Task Ctrl_digits_switch_modes()
    {
        using var ui = await StartSampleAsync();

        await ui.PressAsync(Key.D2, RawInputModifiers.Control);
        Assert.True(ui.Ui.Workspace.IsHistory);

        await ui.PressAsync(Key.D1, RawInputModifiers.Control);
        Assert.True(ui.Ui.Workspace.IsChanges);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_conflicted_file_shows_the_merge_tool_panel_in_the_main_pane(string theme)
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            var status = git.Statuses[SampleRepository.Root];
            git.Statuses[SampleRepository.Root] = status with
            {
                Files = [.. status.Files, new GitFileStatus("src/Ledger/Transfers/TransferLimits.cs", null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true)]
            };
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Conflicts.Count == 1);

        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Conflicts[0];
        await ui.SettleAsync();

        Assert.NotNull(ui.Find<Border>("Open in your merge tool"));
        Assert.Single(ui.Window.GetVisualDescendants().OfType<ConflictView>());
        ui.Render("conflict", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task The_branch_picker_opens_from_the_toolbar_and_the_sidebar()
    {
        using var ui = await StartSampleAsync();

        await ui.ClickAsync("Branches");
        await ui.UntilAsync(() => ui.Ui.Branches.Local.Count > 0);
        Assert.True(ui.Find<ItemsControl>("Local branches").IsEffectivelyVisible);
        ui.Ui.Branches.IsOpen = false;
        await ui.SettleAsync();

        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count > 0);
        await ui.ClickAsync("Branch " + SampleRepository.Branch); // the current branch in the sidebar
        Assert.True(ui.Ui.Branches.IsOpen);
        ui.Ui.Branches.IsOpen = false;
        await ui.SettleAsync();

        await ui.ClickAsync("New branch");
        Assert.True(ui.Ui.Branches.IsOpen);
        BindingErrors.AssertNone();
    }
}
