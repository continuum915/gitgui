using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.Controls;
using GitGui.App.ViewModels;
using GitGui.App.Views;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The diff view (header, hunks, Unified/Split), its states, and discard through a dialog.</summary>
public sealed class DiffViewTests
{
    private const string Settings = "src/Ledger/appsettings.Development.json";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    // Opens the sample and selects the unstaged AccountService.cs, whose diff is the design mockup's.
    private static async Task<UiDriver> StartOnFileAsync(Action<FakeGit>? arrange = null, double width = 1440)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        }, width);
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading);
        await ui.SettleAsync();
        return ui;
    }

    private static IEnumerable<T> InDiff<T>(UiDriver ui) where T : Control =>
        ui.Window.GetVisualDescendants().OfType<DiffView>().Single().GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Unified_and_split_render_the_same_change_and_the_choice_is_saved(string theme)
    {
        using var ui = await StartOnFileAsync();
        Assert.True(ui.Ui.Diff.Rows.Count > 0);
        Assert.True(ui.Find<Button>("Discard").IsEffectivelyVisible);
        ui.Render("diff-unified", Theme(theme));

        await ui.ClickAsync("Split");
        await ui.UntilAsync(() => ui.Git.SavedStates.Count > 0 && ui.Git.SavedStates[^1].Settings!.DiffLayout == DiffLayout.Split);

        Assert.Contains(InDiff<Border>(ui), border => border.Classes.Contains("filler")); // more additions than removals
        ui.Render("diff-split", Theme(theme));
        BindingErrors.AssertNone();
    }

    // In a narrow diff pane the side pill and counts ran under Unified/Split/Discard/Stage file.
    [AvaloniaTheory]
    [InlineData(1440, false)]
    [InlineData(900, true)]
    public async Task A_narrow_pane_moves_the_header_buttons_under_the_file_so_nothing_overlaps(int width, bool spilled)
    {
        using var ui = await StartOnFileAsync(width: width);
        var header = ui.Window.GetVisualDescendants().OfType<SpillRow>().Single();
        var (info, actions) = (header.Children[0], header.Children[1]);

        Assert.Equal(spilled, header.IsSpilled);
        Assert.Equal(spilled, header.Bounds.Height > 40);
        var shown = info.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible && text.Bounds.Width > 0);
        var buttons = actions.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).ToList();
        Assert.Contains(buttons, button => AutomationName(button) == "Stage file");
        foreach (var text in shown)
        {
            var textRect = InWindow(text, ui);
            Assert.All(buttons, button => Assert.False(textRect.Intersects(InWindow(button, ui)), $"'{text.Text}' overlaps {AutomationName(button)}"));
        }

        // Every button stays inside the header.
        var headerRect = InWindow(header, ui);
        Assert.All(buttons, button => Assert.True(headerRect.Contains(InWindow(button, ui)), $"{AutomationName(button)} is cut"));
        if (spilled)
        {
            ui.Render("diff-header-narrow", ThemeVariant.Dark);
        }
    }

    private static Rect InWindow(Control control, UiDriver ui) =>
        new(control.TranslatePoint(default, ui.Window)!.Value, control.Bounds.Size);

    private static string? AutomationName(Control control) => Avalonia.Automation.AutomationProperties.GetName(control);

    [AvaloniaTheory]
    [InlineData("binary", GitDiffKind.Binary, "Binary file: contents are not shown.")]
    [InlineData("too-large", GitDiffKind.TooLarge, "This diff is too large to display.")]
    public async Task Binary_and_too_large_files_show_a_notice_instead_of_lines(string name, GitDiffKind kind, string notice)
    {
        using var ui = await StartOnFileAsync(git => git.DiffContent = new GitDiffContent(kind, string.Empty, notice));

        Assert.Equal(notice, ui.Find<TextBlock>("Diff notice").Text);
        Assert.Empty(ui.Ui.Diff.Rows);
        ui.Render($"diff-{name}", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task A_slow_diff_shows_progress_under_the_header()
    {
        var gate = new TaskCompletionSource<GitDiffContent>();
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.DiffHook = (_, _) => gate.Task;
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);

        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.SettleAsync();

        Assert.True(ui.Find<ProgressBar>("Loading diff").IsEffectivelyVisible);
        ui.Render("diff-loading", ThemeVariant.Light);
        gate.SetResult(new GitDiffContent(GitDiffKind.Text, "@@ -1 +1 @@\n-a\n+b\n"));
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading);
    }

    [AvaloniaFact]
    public async Task Without_a_selection_the_main_pane_asks_for_a_file_and_a_clean_tree_says_so()
    {
        using (var ui = await UiDriver.StartAsync(SampleRepository.Arrange))
        {
            await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);
            Assert.True(ui.Find<StackPanel>("Select a file").IsEffectivelyVisible);
            ui.Render("diff-nothing-selected", ThemeVariant.Dark);
        }

        using var clean = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.Statuses[SampleRepository.Root] = SampleRepository.Status() with { Files = [] };
        });
        await clean.UntilAsync(() => clean.Ui.Changes.IsClean);
        Assert.True(clean.Find<StackPanel>("Working tree clean").IsEffectivelyVisible);
        clean.Render("working-tree-clean", ThemeVariant.Light);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Ignoring_whitespace_reads_the_diff_again_and_turns_hunk_staging_off_with_a_note(string theme)
    {
        using var ui = await StartOnFileAsync();
        Assert.True(ui.Ui.Diff.Hunks.IsAvailable);

        await ui.Ui.Diff.Whitespace.ToggleCommand.ExecuteAsync(null);
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading && ui.Ui.Diff.Notice is not null);
        await ui.SettleAsync();

        Assert.False(ui.Ui.Diff.Hunks.IsAvailable);
        Assert.StartsWith("Staging hunks and lines is off", ui.Find<TextBlock>("Diff notice").Text);
        Assert.True(ui.Git.SavedStates[^1].Settings!.IgnoreWhitespace);
        ui.Render("diff-ignore-whitespace", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_saved_split_layout_is_applied_when_the_window_opens()
    {
        using var ui = await StartOnFileAsync(git => git.State = git.State with { Settings = new AppSettings { DiffLayout = DiffLayout.Split } });

        Assert.True(ui.Ui.Diff.Layout.IsSplit);
        Assert.IsType<DiffSplitRow>(ui.Ui.Diff.Rows[1]);
        Assert.True(ui.Find<Avalonia.Controls.Primitives.ToggleButton>("Split").IsChecked);
        Assert.DoesNotContain(ui.Git.SavedStates, state => state.Settings!.DiffLayout != DiffLayout.Split);
    }

    [AvaloniaFact]
    public async Task Discard_asks_in_a_dialog_then_discards_and_toasts()
    {
        using var ui = await StartOnFileAsync();

        await ui.ClickAsync("Discard");
        Assert.True(ui.Ui.Overlay.IsOpen);
        Assert.Equal("Discard changes to AccountService.cs?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Empty(ui.Git.DiscardCalls);
        ui.Render("discard-dialog", ThemeVariant.Dark);

        await ui.ClickAsync("Discard changes");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith("Discarded", StringComparison.Ordinal) == true);

        Assert.Equal(["src/Ledger/Accounts/AccountService.cs"], Assert.Single(ui.Git.DiscardCalls).Paths);
        Assert.StartsWith("Discarded unstaged changes to src/Ledger/Accounts/AccountService.cs", ui.Ui.Overlay.Toast!.Message);
    }

    [AvaloniaFact]
    public async Task The_header_stage_button_stages_the_file()
    {
        using var ui = await StartOnFileAsync();

        await ui.ClickAsync("Stage file");
        await ui.UntilAsync(() => ui.Git.IndexCalls.Count == 1);
        Assert.Equal(("stage", "src/Ledger/Accounts/AccountService.cs"), (ui.Git.IndexCalls[0].Operation, Assert.Single(ui.Git.IndexCalls[0].Paths)));
    }

    [AvaloniaFact]
    public async Task Hunk_headers_stay_at_the_left_edge_while_code_scrolls_sideways()
    {
        using var ui = await StartOnFileAsync(git => git.DiffContent = new GitDiffContent(GitDiffKind.Text,
            "@@ -1,2 +1,2 @@ context\n-" + new string('x', 400) + "\n+" + new string('y', 400) + "\n"));
        var scroller = ui.Window.GetVisualDescendants().OfType<ScrollViewer>().Single(viewer => viewer.Classes.Contains("diff"));

        scroller.Offset = new Avalonia.Vector(300, 0);
        await ui.SettleAsync();

        var hunk = InDiff<StackPanel>(ui).Single(panel => panel.Classes.Contains("hunk-content"));
        Assert.Equal(300, Assert.IsType<TranslateTransform>(hunk.RenderTransform).X);
    }

    [AvaloniaFact]
    public async Task A_10k_line_diff_realizes_only_the_visible_rows()
    {
        var text = "@@ -1,5000 +1,5000 @@\n" + string.Join('\n', Enumerable.Range(0, 10_000).Select(i => (i % 2 == 0 ? "-" : "+") + "line " + i)) + "\n";
        using var ui = await StartOnFileAsync(git => git.DiffContent = new GitDiffContent(GitDiffKind.Text, text));

        Assert.Equal(10_001, ui.Ui.Diff.Rows.Count);
        var realized = ui.Window.GetVisualDescendants().OfType<DiffView>().Single().FindControl<ItemsControl>("DiffRows")!.GetRealizedContainers().Count();
        Assert.InRange(realized, 1, 100);
    }
}
