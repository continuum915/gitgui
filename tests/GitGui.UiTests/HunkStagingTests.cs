using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.Views;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Live Stage hunk / Unstage hunk buttons on the diff's hunk headers.</summary>
public sealed class HunkStagingTests
{
    private const string File = "src/Ledger/Accounts/AccountService.cs";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static IEnumerable<Button> HunkButtons(UiDriver ui, string label) =>
        ui.Window.GetVisualDescendants().OfType<DiffView>().Single().GetVisualDescendants().OfType<Button>()
            .Where(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == label);

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Stage_hunk_then_unstage_hunk_from_the_staged_side(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working.Single(entry => entry.Path == File);
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading && HunkButtons(ui, "Stage hunk").Any());
        await ui.SettleAsync();

        var stage = HunkButtons(ui, "Stage hunk").First();
        Assert.True(stage.IsEffectivelyEnabled);
        ui.Render("diff-stage-hunk", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync(stage);
        await ui.UntilAsync(() => ui.Git.HunkCalls.Count == 1);
        Assert.Equal((File, HunkAction.Stage), (ui.Git.HunkCalls[0].Path, ui.Git.HunkCalls[0].Action));
        Assert.NotEmpty(ui.Git.HunkCalls[0].Lines);
        await ui.UntilAsync(() => ui.Ui.State.Message == $"Staged a hunk of {File}.");

        // The sample file is partly staged, so it is listed on both sides; its staged diff offers Unstage hunk.
        ui.Ui.Changes.SelectedStaged = ui.Ui.Changes.Staged.Single(entry => entry.Path == File);
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading && HunkButtons(ui, "Unstage hunk").Any());
        await ui.ClickAsync(HunkButtons(ui, "Unstage hunk").First());
        await ui.UntilAsync(() => ui.Git.HunkCalls.Count == 2);
        Assert.Equal(HunkAction.Unstage, ui.Git.HunkCalls[1].Action);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Discard_hunk_asks_in_a_danger_dialog_then_discards(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working.Single(entry => entry.Path == File);
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading && HunkButtons(ui, "Stage hunk").Any());
        await ui.SettleAsync();

        await ui.ClickAsync(ui.FindAll<Button>("Discard hunk").First(button => button.IsEffectivelyVisible));
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        await ui.SettleAsync();
        Assert.Equal("Discard this hunk of AccountService.cs?", ui.Ui.Overlay.Dialog!.Title);
        ui.Render("discard-hunk-dialog", Theme(theme));
        BindingErrors.AssertNone();

        // The dialog's confirm button shares its name with the hunk buttons behind the scrim.
        var diff = ui.Window.GetVisualDescendants().OfType<DiffView>().Single();
        await ui.ClickAsync(ui.FindAll<Button>("Discard hunk").Single(button => button.IsEffectivelyVisible && !button.GetVisualAncestors().Contains(diff)));
        await ui.UntilAsync(() => ui.Git.HunkCalls.Count == 1);
        Assert.Equal(HunkAction.Discard, ui.Git.HunkCalls[0].Action);
        Assert.Equal(1, ui.Git.BackupCalls);
    }

    private static async Task<UiDriver> OnFileAsync(Action<GitGui.UnitTests.Support.FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working.Single(entry => entry.Path == File);
        await ui.UntilAsync(() => !ui.Ui.Diff.IsLoading && HunkButtons(ui, "Stage hunk").Any());
        await ui.SettleAsync();
        return ui;
    }

    private static Button[] TickBoxes(UiDriver ui) =>
        ui.Window.GetVisualDescendants().OfType<DiffView>().Single().GetVisualDescendants().OfType<Button>()
            .Where(button => button.Classes.Contains("pick") && button.IsEffectivelyVisible).ToArray();

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Ticking_two_lines_stages_just_them(string theme)
    {
        using var ui = await OnFileAsync();
        var boxes = TickBoxes(ui);
        Assert.Equal(ui.Ui.Diff.Lines.Count(line => line.Mark is not null), boxes.Length); // context lines have none

        await ui.ClickAsync(boxes[0]);
        await ui.ClickAsync(boxes[3]);
        await ui.SettleAsync();

        var diff = ui.Window.GetVisualDescendants().OfType<DiffView>().Single();
        Assert.Contains(diff.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "Stage 2 lines");
        Assert.True(ui.Find<Button>("Clear ticked lines").IsEffectivelyVisible);
        Assert.Contains(boxes[0].Classes, name => name == "on");
        ui.Render("diff-ticked-lines", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync(HunkButtons(ui, "Stage hunk").First(button => button.IsEffectivelyVisible));
        await ui.UntilAsync(() => ui.Git.HunkCalls.Count == 1);
        Assert.Equal(2, ui.Git.HunkCalls[0].Selected!.Count);
    }

    [AvaloniaFact]
    public async Task Split_has_tick_boxes_on_each_side_and_esc_clears_them()
    {
        using var ui = await OnFileAsync(git => git.State = git.State with { DiffLayout = GitGui.Domain.App.DiffLayout.Split });
        await ui.UntilAsync(() => ui.Ui.Diff.Layout.IsSplit && TickBoxes(ui).Length > 0);

        var boxes = TickBoxes(ui);
        Assert.Equal(ui.Ui.Diff.Lines.Count(line => line.Mark is not null), boxes.Length);
        await ui.ClickAsync(boxes[0]);
        await ui.ClickAsync(boxes[^1]);
        await ui.SettleAsync();
        Assert.Equal("Stage 2 lines", ui.Ui.Diff.Hunks.Picker.Hunk!.Picks.Label);
        ui.Render("diff-ticked-lines-split", ThemeVariant.Dark);

        await ui.PressAsync(Avalonia.Input.Key.Escape);

        Assert.Null(ui.Ui.Diff.Hunks.Picker.Hunk);
        Assert.DoesNotContain(TickBoxes(ui), box => box.Classes.Contains("on"));
    }

    [AvaloniaFact]
    public async Task History_diffs_have_no_hunk_buttons()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);
        await ui.ClickAsync("Show history");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);
        ui.Ui.History.SelectedCommit = ui.Ui.History.Commits[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await ui.SettleAsync();

        Assert.Empty(HunkButtons(ui, "Stage hunk"));
        Assert.Empty(HunkButtons(ui, "Unstage hunk"));
    }
}
