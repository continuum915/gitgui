using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The cherry-pick dialog from the sidebar and the palette, a stopped pick and an empty pick in the bar.</summary>
public sealed class CherryPickDialogTests
{
    private const string Spike = "refs/heads/spike/audit-trail";
    private const string First = "src/Ledger/Accounts/AccountService.cs";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    internal static async Task<CherryPickForm> FormAsync(UiDriver ui)
    {
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: CherryPickForm { IsLoading: false, Check.IsLoading: false } });
        await ui.SettleAsync();
        return (CherryPickForm)ui.Ui.Overlay.Dialog!.Body!;
    }

    internal static async Task<CherryPickForm> OpenFromSidebarAsync(UiDriver ui, string? theme = null)
    {
        await ui.HoverAsync(ui.Find<Button>("Branch spike/audit-trail"));
        if (theme is not null)
        {
            ui.Render("cherry-pick-sidebar-hover", Theme(theme));
        }

        await ui.ClickAsync("Cherry-pick from spike/audit-trail");
        return await FormAsync(ui);
    }

    private static GitRepositoryStatus Picking(GitFileStatus file, int remaining)
    {
        var status = SampleRepository.Status();
        return status with
        {
            Files = [file, .. status.Files.Skip(2)],
            HasConflicts = file.IsUnmerged,
            InProgressOperation = GitOperationKind.CherryPick,
            Operation = new GitOperationProgress(GitOperationKind.CherryPick)
            {
                Source = "c2d95f3",
                CurrentCommitId = "c2d95f3e" + new string('0', 32),
                CurrentSubject = "Show the audit trail in the report",
                Remaining = remaining
            }
        };
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_sidebar_branch_opens_the_dialog_with_applied_merge_and_ticked_rows_and_a_conflict_preview(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 1000);
        ui.Ui.H.CommitActions.StopsAt = (_, ids) => new RebaseStop(2, new RebaseCommit(ids[0], "Show the audit trail in the report"), [First, "src/Ledger/appsettings.Development.json"]);

        var form = await OpenFromSidebarAsync(ui, theme);
        Assert.Equal($"Cherry-pick onto {SampleRepository.Branch}", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal("spike/audit-trail", form.Selected!.Name);
        Assert.False(ui.Find<CheckBox>("Pick 8b41e07").IsEffectivelyEnabled); // already applied
        Assert.False(ui.Find<CheckBox>("Pick 5e6f7a8").IsEffectivelyEnabled); // a merge
        Assert.False(ui.Find<CheckBox>("Pick c2d95f3").IsChecked);

        await ui.ClickAsync("Select all new");
        form = await FormAsync(ui);
        Assert.True(ui.Find<CheckBox>("Pick c2d95f3").IsChecked);
        Assert.Equal("2 commits, applied oldest first", ui.Find<TextBlock>("Cherry-pick summary").Text);
        Assert.StartsWith("Stops at commit 2 of 2 (Show the audit trail in the report)", ui.Find<TextBlock>("Cherry-pick conflict line").Text);
        Assert.Equal(DialogTone.Warning, ui.Ui.Overlay.Dialog!.Tone);
        Assert.Equal("git cherry-pick --empty=drop 3f9a2c1 c2d95f3", ui.Ui.Overlay.Dialog.Command);
        Assert.True(ui.Find<TextBlock>("Uncommitted changes note").IsEffectivelyVisible); // the sample has uncommitted changes
        ui.Find<ToggleButton>("Show conflicting files").IsChecked = true;
        await ui.SettleAsync();
        ui.Render("cherry-pick-dialog", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_palette_opens_the_dialog_and_a_leftover_list_is_called_out(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 1000);
        ui.Ui.H.CommitActions.Candidates["refs/heads/main"] = FakeCommitActions.Make(leftover: true);

        await ui.PressAsync(Avalonia.Input.Key.K, Avalonia.Input.RawInputModifiers.Control);
        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "cherry-pick from");
        Assert.Equal("Cherry-pick from a branch…", ui.Ui.Palette.Rows[0].Label);
        await ui.PressAsync(Avalonia.Input.Key.Enter);
        await FormAsync(ui);
        await ui.TypeAsync(ui.Find<TextBox>("Branch to cherry-pick from"), "main");
        var form = await FormAsync(ui);
        await ui.ClickAsync("Pick 3f9a2c1");
        form = await FormAsync(ui);

        Assert.Equal("main", form.Selected!.Name);
        Assert.True(ui.Find<ContentControl>("Leftover list").IsEffectivelyVisible);
        Assert.Equal("No conflicts expected", ui.Find<TextBlock>("Cherry-pick check line").Text);
        Assert.True(form.Request!.ClearLeftover);
        ui.Render("cherry-pick-leftover", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_stopped_pick_shows_the_bar_with_the_remaining_count_and_the_conflict_editor(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        ui.Ui.H.ConflictFiles.Files[First] = FakeConflicts.Text(First, FakeConflicts.TwoRegions());
        var stopped = Picking(new GitFileStatus(First, null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true), remaining: 1);
        ui.Ui.H.CommitActions.Picked = _ => ui.Git.Statuses[SampleRepository.Root] = stopped;
        ui.Ui.H.CommitActions.Result = new RebaseResult(RebaseOutcome.Stopped, 1, 2, [First]);

        await OpenFromSidebarAsync(ui);
        await ui.ClickAsync("Select all new");
        await FormAsync(ui);
        await ui.ClickAsync(ui.FindAll<Button>("Cherry-pick").Last());
        await ui.UntilAsync(() => ui.Ui.Changes.SelectedWorking?.Path == First);
        await ui.UntilAsync(() => ui.Ui.Workspace.MainContent is ConflictEditorViewModel { IsEditor: true });
        await ui.SettleAsync();

        Assert.Equal("Stopped at commit 1 of 2 · 1 file has conflicts", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal("Cherry-picking c2d95f3", ui.Find<TextBlock>("Operation title").Text);
        Assert.Equal("1 more after this · 1 conflict left", ui.Find<TextBlock>("Operation detail").Text);
        Assert.False(ui.Find<Button>("Continue").IsEffectivelyEnabled);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        ui.Render("cherry-pick-stopped", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task An_empty_pick_says_so_in_the_bar_and_skip_is_the_way_on(string theme)
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            var unstaged = new GitFileStatus("src/Ledger/appsettings.Development.json", null, GitFileState.Unmodified, GitFileState.Modified, false);
            git.Statuses[SampleRepository.Root] = Picking(unstaged, remaining: 0) with { Files = [unstaged] }; // nothing staged, no conflicts
        });
        await ui.UntilAsync(() => ui.Ui.Operation.Steps.IsVisible);
        await ui.SettleAsync();

        Assert.Equal("c2d95f3 has no changes left after your resolution", ui.Find<TextBlock>("Operation hint").Text);
        Assert.False(ui.Find<Button>("Continue").IsEffectivelyEnabled);
        Assert.Equal("Nothing to commit: skip it", ui.Ui.Operation.Steps.ContinueTooltip);
        Assert.True(ui.Find<Button>("Skip…").IsEffectivelyEnabled);
        ui.Render("cherry-pick-empty", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_remote_branch_row_offers_cherry_pick_too()
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.AddRepository(@"C:\src\ledger-service", SampleRepository.Status());
        }, height: 1000);
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Remotes.Count > 0);
        await ui.SettleAsync();
        const string remote = "origin/" + SampleRepository.RemoteOnly;

        await ui.HoverAsync(ui.Find<Button>(remote));
        await ui.ClickAsync($"Cherry-pick from {remote}");
        var form = await FormAsync(ui);

        Assert.Equal(remote, form.Selected!.Name);
        Assert.Throws<InvalidOperationException>(() => ui.Find<Button>($"Cherry-pick from {SampleRepository.Branch}")); // never the current branch
        BindingErrors.AssertNone();
    }
}
