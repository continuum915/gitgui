using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Finishing a rebase, cherry-pick or revert from the operation bar, without a terminal.</summary>
public sealed class ContinueAndSkipTests
{
    private const string First = "src/Ledger/Accounts/AccountService.cs";
    private const string Second = "src/Ledger/appsettings.Development.json";
    private const string Commit = "8b41e07a00000000000000000000000000000000";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    /// <summary>Paused at <paramref name="step"/> of 3 with <paramref name="conflict"/> unmerged (or resolved and staged).</summary>
    private static GitRepositoryStatus Paused(GitOperationKind kind, int step, string conflict, bool resolved)
    {
        var status = SampleRepository.Status();
        var file = resolved
            ? new GitFileStatus(conflict, null, GitFileState.Modified, GitFileState.Unmodified, false)
            : new GitFileStatus(conflict, null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true);
        return status with
        {
            Branch = status.Branch with { Head = "(detached)" },
            Files = [file],
            HasConflicts = !resolved,
            InProgressOperation = kind,
            Operation = new GitOperationProgress(kind)
            {
                Branch = SampleRepository.Branch,
                Onto = "origin/main",
                Source = Commit[..7],
                Step = kind == GitOperationKind.Rebase ? step : 0,
                Total = kind == GitOperationKind.Rebase ? 3 : 0,
                CurrentCommitId = Commit,
                CurrentSubject = "Record who changed each account"
            }
        };
    }

    private static async Task<UiDriver> StartAsync(GitRepositoryStatus status)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.Statuses[SampleRepository.Root] = status;
        });
        await ui.UntilAsync(() => ui.Ui.Operation.Steps.IsVisible);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Resolve_continue_stop_again_resolve_continue_finish(string theme)
    {
        using var ui = await StartAsync(Paused(GitOperationKind.Rebase, 2, First, resolved: false));
        var resolving = First;
        ui.Git.IndexHook = _ => { ui.Git.Statuses[SampleRepository.Root] = Paused(GitOperationKind.Rebase, resolving == First ? 2 : 3, resolving, resolved: true); return Task.CompletedTask; };
        ui.Ui.H.Rebase.Stepped = (_, _) =>
        {
            if (resolving == First)
            {
                resolving = Second;
                ui.Git.Statuses[SampleRepository.Root] = Paused(GitOperationKind.Rebase, 3, Second, resolved: false);
                ui.Ui.H.Rebase.StepResult = new RebaseResult(RebaseOutcome.Replayed, 3, 3, []);
            }
            else
            {
                ui.Git.Statuses[SampleRepository.Root] = SampleRepository.Status();
            }
        };
        ui.Ui.H.Rebase.StepResult = new RebaseResult(RebaseOutcome.Stopped, 3, 3, [Second]);

        Assert.False(ui.Find<Button>("Continue").IsEffectivelyEnabled);
        ui.Render("operation-bar-continue-blocked", Theme(theme));

        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Conflicts[0];
        await ui.SettleAsync();
        await ui.ClickAsync("Mark resolved");
        await ui.UntilAsync(() => ui.Ui.Operation.Steps.ContinueHint is null);
        await ui.SettleAsync();
        Assert.True(ui.Find<Button>("Continue").IsEffectivelyEnabled);
        Assert.Equal("Continue from the bar above to commit this step.", ui.Ui.Commit.Hint);
        ui.Render("operation-bar-continue", Theme(theme));

        await ui.ClickAsync("Continue");
        await ui.UntilAsync(() => ui.Ui.Changes.SelectedWorking?.Path == Second);
        await ui.SettleAsync();
        Assert.Equal("Stopped at commit 3 of 3 · 1 file has conflicts", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal("step 3 of 3 · 1 conflict left", ui.Find<TextBlock>("Operation detail").Text);

        await ui.ClickAsync("Mark resolved");
        await ui.UntilAsync(() => ui.Ui.Operation.Steps.ContinueHint is null);
        await ui.ClickAsync("Continue");
        await ui.UntilAsync(() => !ui.Ui.Operation.IsVisible);
        await ui.SettleAsync();

        Assert.Equal($"Rebased {SampleRepository.Branch} onto origin/main · 3 commits replayed", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal([(GitOperationKind.Rebase, "--continue"), (GitOperationKind.Rebase, "--continue")], ui.Ui.H.Rebase.StepCalls);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Skip_asks_first_naming_the_commit(string theme)
    {
        using var ui = await StartAsync(Paused(GitOperationKind.Rebase, 2, First, resolved: false));
        ui.Ui.H.Rebase.Stepped = (_, _) => ui.Git.Statuses[SampleRepository.Root] = SampleRepository.Status();

        await ui.ClickAsync("Skip…");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        await ui.SettleAsync();
        Assert.Equal("Skip 8b41e07 Record who changed each account?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal("git rebase --skip", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("operation-skip-dialog", Theme(theme));

        await ui.ClickAsync("Skip commit");
        await ui.UntilAsync(() => !ui.Ui.Operation.IsVisible);

        Assert.Equal((GitOperationKind.Rebase, "--skip"), Assert.Single(ui.Ui.H.Rebase.StepCalls));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_cherry_pick_continues_from_the_bar()
    {
        using var ui = await StartAsync(Paused(GitOperationKind.CherryPick, 0, First, resolved: true));
        ui.Ui.H.Rebase.Stepped = (_, _) => ui.Git.Statuses[SampleRepository.Root] = SampleRepository.Status();

        Assert.Equal("Cherry-picking 8b41e07", ui.Find<TextBlock>("Operation title").Text);
        await ui.ClickAsync("Continue");
        await ui.UntilAsync(() => !ui.Ui.Operation.IsVisible);

        Assert.Equal("Cherry-picked 8b41e07", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal((GitOperationKind.CherryPick, "--continue"), Assert.Single(ui.Ui.H.Rebase.StepCalls));
    }
}
