using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;
using GitGui.App.Views;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The history list (refs, author, age, hash) and the commit detail with its files and diff.</summary>
public sealed class HistoryViewTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartInHistoryAsync(Action<GitGui.UnitTests.Support.FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        await ui.ClickAsync("Show history");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Selecting_a_commit_shows_its_header_files_and_first_files_diff(string theme)
    {
        using var ui = await StartInHistoryAsync();
        Assert.True(ui.Find<StackPanel>("Select a commit").IsEffectivelyVisible);
        ui.Render("history-nothing-selected", Theme(theme));

        ui.Ui.History.SelectedCommit = ui.Ui.History.Commits[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await ui.SettleAsync();

        Assert.Equal("src/Ledger/Accounts/AccountService.cs", ui.Ui.History.Details.SelectedFile?.Path);
        Assert.Equal("AccountService.cs", ui.Ui.Diff.Header?.Name);
        Assert.True(ui.Find<ListBox>("Files in the commit").IsEffectivelyVisible);
        Assert.Contains(ui.Window.GetVisualDescendants().OfType<Border>(),
            border => border.Classes.Contains("cur") && border.IsEffectivelyVisible); // the checked-out branch pill
        ui.Render("history-detail", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Every_row_draws_its_graph_with_filled_dots_for_commits_that_have_refs()
    {
        using var ui = await StartInHistoryAsync();
        await ui.SettleAsync();

        var cells = ui.Window.GetVisualDescendants().OfType<GitGui.App.Controls.CommitGraphCell>().Where(cell => cell.IsEffectivelyVisible).ToArray();
        Assert.Equal(ui.Ui.History.Commits.Count, cells.Length);
        Assert.All(cells, cell => Assert.NotNull(cell.Row));
        Assert.All(cells, cell => Assert.Equal(26, cell.Bounds.Height)); // edge to edge, so lines meet between rows
        Assert.Equal(ui.Ui.History.Commits.Select(row => row.HasRefs), cells.Select(cell => cell.Filled));
        Assert.Contains(cells, cell => cell.Row!.Bottom.Any(edge => edge.From != edge.To)); // the sample has a merge
    }

    [AvaloniaFact]
    public async Task History_gets_a_wider_middle_pane_and_changes_gets_its_own_width_back()
    {
        using var ui = await StartInHistoryAsync();
        var middle = ui.Window.FindControl<Grid>("Panes")!.ColumnDefinitions[2];

        Assert.Equal(520, middle.Width.Value);
        await ui.ClickAsync("Show changes");
        Assert.Equal(330, middle.Width.Value);
    }

    [AvaloniaFact]
    public async Task Edit_branch_commits_is_shown_in_history_only()
    {
        using var ui = await StartInHistoryAsync();

        var button = ui.Find<Button>("Edit branch commits");
        Assert.True(button.IsEffectivelyEnabled);
        Assert.StartsWith("Reorder, reword, squash", ToolTip.GetTip(button) as string, StringComparison.Ordinal);

        await ui.ClickAsync("Show changes");
        Assert.Empty(ui.FindAll<Button>("Edit branch commits"));
    }

    [AvaloniaFact]
    public async Task Scrolling_near_the_end_loads_the_next_page()
    {
        using var ui = await StartInHistoryAsync(git =>
        {
            git.Log.Clear();
            var start = DateTimeOffset.Now;
            for (var i = 0; i < HistoryViewModel.PageSize + 20; i++)
            {
                git.Log.Add(new GitCommitSummary($"{i:x8}00000000", $"commit {i}", "Ann", start.AddMinutes(-i), [$"{i + 1:x8}00000000"]));
            }
        });
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count == HistoryViewModel.PageSize);
        Assert.True(ui.Find<Button>("Load more").IsEffectivelyVisible);

        var scroller = ui.Find<ListBox>("Commits").GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.Offset = new Avalonia.Vector(0, scroller.Extent.Height);
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count == HistoryViewModel.PageSize + 20);

        Assert.Empty(ui.FindAll<Button>("Load more"));
    }
}
