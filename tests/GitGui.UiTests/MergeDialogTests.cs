using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The merge dialog from the toolbar, a sidebar branch row and a diverged pull's toast.</summary>
public sealed class MergeDialogTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<MergeForm> FormAsync(UiDriver ui)
    {
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: MergeForm { IsLoading: false } });
        await ui.SettleAsync();
        return (MergeForm)ui.Ui.Overlay.Dialog!.Body!;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_toolbar_opens_the_dialog_and_a_typed_branch_is_previewed(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        Assert.True(ui.Find<Button>("Merge").IsEffectivelyEnabled);

        await ui.ClickAsync("Merge");
        await FormAsync(ui);
        Assert.Equal($"Merge into {SampleRepository.Branch}", ui.Find<TextBlock>("Dialog title").Text);
        await ui.TypeAsync(ui.Find<TextBox>("Branch to merge"), "main");
        var form = await FormAsync(ui);

        Assert.Equal("main", form.Selected!.Name);
        Assert.Equal($"Merge main into {SampleRepository.Branch}", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal("Clean merge · 2 commits, creates a merge commit", ui.Find<TextBlock>("Merge preview line").Text);
        Assert.True(ui.Find<CheckBox>("Stash my changes first").IsChecked); // the sample has uncommitted changes
        Assert.Equal("git merge --ff --autostash --no-edit -- main", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("merge-dialog", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_sidebar_branch_with_conflicts_shows_a_warning_preview(string theme)
    {
        using var ui = await UiDriver.StartAsync(git => SampleRepository.Arrange(git), height: 1000);
        ui.Ui.H.Merge.Previews["refs/heads/spike/audit-trail"] = FakeMerge.Make("refs/heads/spike/audit-trail", MergePreviewKind.Conflicts, 3,
            "src/Ledger/Accounts/AccountService.cs", "src/Ledger/appsettings.Development.json");

        await ui.HoverAsync(ui.Find<Button>("Branch spike/audit-trail"));
        await ui.ClickAsync("Merge spike/audit-trail into the current branch");
        await FormAsync(ui);

        Assert.Equal(DialogTone.Warning, ui.Ui.Overlay.Dialog!.Tone);
        Assert.Equal("Conflicts in 2 files · 3 commits", ui.Find<TextBlock>("Merge preview line").Text);
        Assert.True(ui.Find<TextBlock>("Merge alert").IsEffectivelyVisible);
        ui.Render("merge-dialog-conflicts", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Merging_into_conflicts_shows_changes_with_the_conflict_selected()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        var conflicted = SampleRepository.Status() with
        {
            Files = [new GitFileStatus("src/Ledger/Accounts/AccountService.cs", null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true)],
            HasConflicts = true,
            InProgressOperation = GitOperationKind.Merge
        };
        ui.Ui.H.Merge.Merged = _ => ui.Git.Statuses[SampleRepository.Root] = conflicted;
        ui.Ui.H.Merge.Result = new MergeResult(MergeOutcome.Conflicted, ["src/Ledger/Accounts/AccountService.cs"]);

        await ui.ClickAsync("Merge");
        await ui.TypeAsync(ui.Find<TextBox>("Branch to merge"), "main");
        await FormAsync(ui);
        await ui.ClickAsync(ui.FindAll<Button>("Merge").Last()); // the dialog's button, after the toolbar's
        await ui.UntilAsync(() => ui.Ui.Changes.SelectedWorking?.Path == "src/Ledger/Accounts/AccountService.cs");
        await ui.SettleAsync();

        Assert.Equal("Merge of main stopped · 1 file has conflicts", ui.Ui.Overlay.Toast!.Message);
        Assert.True(ui.Ui.Overlay.Toast.IsWarning);
        Assert.False(ui.Find<Button>("Merge").IsEffectivelyEnabled); // a merge is now in progress
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_diverged_pull_toast_offers_to_merge_the_upstream(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        var diverged = SampleRepository.Status() with { Branch = SampleRepository.Status().Branch with { AheadBy = 1, BehindBy = 2 } };
        ui.Git.Statuses[SampleRepository.Root] = diverged;
        await ui.Ui.H.Sessions.RefreshAsync();
        await ui.SettleAsync();
        ui.Git.PullFailure = new GitCommandException("Pull was refused: your branch and its upstream have diverged. Nothing was changed.", new GitCommandResult(1, "", "fatal: Not possible to fast-forward"), isRefusal: true);

        await ui.ClickAsync("Pull");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.HasAction == true);
        await ui.SettleAsync();
        Assert.StartsWith("Pull was refused", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal($"Merge origin/{SampleRepository.Branch}…", ui.Find<Button>("Toast action").Content);
        ui.Render("pull-diverged-toast", Theme(theme));

        await ui.ClickAsync("Toast action");
        var form = await FormAsync(ui);
        Assert.Equal($"origin/{SampleRepository.Branch}", form.Selected!.Name);
        BindingErrors.AssertNone();
    }
}
