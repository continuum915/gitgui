using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The rebase dialog from the toolbar, a sidebar branch row and a diverged pull's toast.</summary>
public sealed class RebaseDialogTests
{
    private const string Spike = "refs/heads/spike/audit-trail";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<RebaseForm> FormAsync(UiDriver ui)
    {
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RebaseForm { IsLoading: false } });
        await ui.SettleAsync();
        return (RebaseForm)ui.Ui.Overlay.Dialog!.Body!;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_toolbar_opens_the_dialog_and_a_typed_branch_is_previewed(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        Assert.True(ui.Find<Button>("Rebase").IsEffectivelyEnabled);

        await ui.ClickAsync("Rebase");
        await FormAsync(ui);
        await ui.TypeAsync(ui.Find<TextBox>("Branch to rebase onto"), "main");
        var form = await FormAsync(ui);

        Assert.Equal("main", form.Selected!.Name);
        Assert.Equal($"Rebase {SampleRepository.Branch} onto main", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal("Replays 2 commits onto main", ui.Find<TextBlock>("Rebase preview line").Text);
        Assert.True(ui.Find<CheckBox>("Stash my changes first").IsChecked); // the sample has uncommitted changes
        Assert.Equal("git rebase --merge --no-rebase-merges --no-update-refs --no-autosquash --autostash main", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("rebase-dialog", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_sidebar_branch_shows_the_conflict_preview_and_the_pushed_warning(string theme)
    {
        using var ui = await UiDriver.StartAsync(git => SampleRepository.Arrange(git), height: 1000);
        ui.Ui.H.Rebase.Previews[Spike] = ConflictPreview();

        await ui.HoverAsync(ui.Find<Button>("Branch spike/audit-trail"));
        await ui.ClickAsync("Rebase the current branch onto spike/audit-trail");
        await FormAsync(ui);

        Assert.Equal(DialogTone.Warning, ui.Ui.Overlay.Dialog!.Tone);
        Assert.StartsWith("Stops at commit 2 of 3 (Record who changed each account)", ui.Find<TextBlock>("Rebase conflict line").Text);
        Assert.True(ui.Find<ContentControl>("Pushed commits warning").IsEffectivelyVisible);
        ui.Find<ToggleButton>("Show conflicting files").IsChecked = true;
        await ui.SettleAsync();
        ui.Render("rebase-dialog-conflicts", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_rebase_that_stops_shows_changes_with_the_conflict_selected()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        const string path = "src/Ledger/Accounts/AccountService.cs";
        var conflicted = SampleRepository.Status() with
        {
            Files = [new GitFileStatus(path, null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true)],
            HasConflicts = true,
            InProgressOperation = GitOperationKind.Rebase,
            Operation = new GitOperationProgress(GitOperationKind.Rebase) { Branch = SampleRepository.Branch, Onto = "main", Step = 2, Total = 3 }
        };
        ui.Ui.H.Rebase.Rebased = _ => ui.Git.Statuses[SampleRepository.Root] = conflicted;
        ui.Ui.H.Rebase.Result = new RebaseResult(RebaseOutcome.Stopped, 2, 3, [path]);

        await ui.ClickAsync("Rebase");
        await ui.TypeAsync(ui.Find<TextBox>("Branch to rebase onto"), "main");
        await FormAsync(ui);
        await ui.ClickAsync(ui.FindAll<Button>("Rebase").Last()); // the dialog's button, after the toolbar's
        await ui.UntilAsync(() => ui.Ui.Changes.SelectedWorking?.Path == path);
        await ui.SettleAsync();

        Assert.Equal("Rebase stopped at commit 2 of 3 · 1 file has conflicts", ui.Ui.Overlay.Toast!.Message);
        Assert.True(ui.Ui.Overlay.Toast.IsWarning);
        Assert.False(ui.Find<Button>("Rebase").IsEffectivelyEnabled); // a rebase is now in progress
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_diverged_pull_toast_offers_merge_and_rebase(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        var diverged = SampleRepository.Status() with { Branch = SampleRepository.Status().Branch with { AheadBy = 1, BehindBy = 2 } };
        ui.Git.Statuses[SampleRepository.Root] = diverged;
        await ui.Ui.H.Sessions.RefreshAsync();
        await ui.SettleAsync();
        ui.Git.PullFailure = new GitCommandException("Pull was refused: your branch and its upstream have diverged. Nothing was changed.", new GitCommandResult(1, "", "fatal: Not possible to fast-forward"), isRefusal: true);

        await ui.ClickAsync("Pull");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.HasSecondAction == true);
        await ui.SettleAsync();
        Assert.Equal($"Merge origin/{SampleRepository.Branch}…", ui.Find<Button>("Toast action").Content);
        Assert.Equal($"Rebase onto origin/{SampleRepository.Branch}…", ui.Find<Button>("Toast second action").Content);
        ui.Render("pull-diverged-toast-rebase", Theme(theme));

        await ui.ClickAsync("Toast second action");
        var form = await FormAsync(ui);
        Assert.Equal($"origin/{SampleRepository.Branch}", form.Selected!.Name);
        BindingErrors.AssertNone();
    }

    private static RebasePreview ConflictPreview()
    {
        RebaseCommit[] commits =
        [
            new("3f9a2c1d" + new string('0', 32), "Add the audit table"),
            new("8b41e07a" + new string('0', 32), "Record who changed each account"),
            new("c2d95f3e" + new string('0', 32), "Show the audit trail in the report")
        ];
        return new RebasePreview(RebasePreviewKind.Conflicts, commits, new RebaseCommits("head", "spike-tip"), "spike/audit-trail")
        {
            Dropped = 1,
            StopsAt = new RebaseStop(2, commits[1], ["src/Ledger/Accounts/AccountService.cs", "src/Ledger/appsettings.Development.json"]),
            Upstream = $"origin/{SampleRepository.Branch}",
            Pushed = 2
        };
    }
}
