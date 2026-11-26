using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The operation bar under the toolbar, and aborting from it.</summary>
public sealed class OperationBarTests
{
    private const string Conflicted = "src/Ledger/Accounts/AccountService.cs";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static GitRepositoryStatus WithConflict(GitOperationKind kind, GitOperationProgress operation, string head)
    {
        var status = SampleRepository.Status();
        return status with
        {
            Branch = status.Branch with { Head = head },
            Files = [new GitFileStatus(Conflicted, null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true), .. status.Files.Skip(1)],
            HasConflicts = true,
            InProgressOperation = kind,
            Operation = operation
        };
    }

    private static GitRepositoryStatus Merging() =>
        WithConflict(GitOperationKind.Merge, new GitOperationProgress(GitOperationKind.Merge) { Source = "main" }, SampleRepository.Branch);

    private static Task<UiDriver> StartAsync(GitRepositoryStatus status) => UiDriver.StartAsync(git =>
    {
        SampleRepository.Arrange(git);
        git.Statuses[SampleRepository.Root] = status;
    });

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_merge_with_conflicts_shows_the_bar(string theme)
    {
        using var ui = await StartAsync(Merging());
        await ui.UntilAsync(() => ui.Ui.Operation.IsVisible);
        await ui.SettleAsync();

        Assert.Equal($"Merging main into {SampleRepository.Branch}", ui.Find<TextBlock>("Operation title").Text);
        Assert.Equal("1 conflict left", ui.Find<TextBlock>("Operation detail").Text);
        Assert.True(ui.Find<Button>("Abort merge…").IsEffectivelyEnabled);
        Assert.False(ui.Find<Button>("Merge").IsEffectivelyEnabled);
        ui.Render("operation-bar-merge", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_rebase_started_in_a_terminal_shows_its_step(string theme)
    {
        var rebase = new GitOperationProgress(GitOperationKind.Rebase) { Branch = SampleRepository.Branch, Onto = "origin/main", Step = 2, Total = 4, OriginalHead = "3f2a91c0d1e2" };
        using var ui = await StartAsync(WithConflict(GitOperationKind.Rebase, rebase, "(detached)"));
        await ui.UntilAsync(() => ui.Ui.Operation.IsVisible);
        await ui.SettleAsync();

        Assert.Equal($"Rebasing {SampleRepository.Branch} onto origin/main", ui.Find<TextBlock>("Operation title").Text);
        Assert.Equal("step 2 of 4 · 1 conflict left", ui.Find<TextBlock>("Operation detail").Text);
        Assert.Equal("Resolve each conflict below, then Mark resolved.", ui.Find<TextBlock>("Operation hint").Text);
        Assert.False(ui.Find<Button>("Continue").IsEffectivelyEnabled); // One conflict is left
        Assert.True(ui.Find<Button>("Skip…").IsEffectivelyEnabled);
        ui.Render("operation-bar-rebase", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Abort_asks_first_then_the_bar_goes_away(string theme)
    {
        using var ui = await StartAsync(Merging());
        await ui.UntilAsync(() => ui.Ui.Operation.IsVisible);
        ui.Ui.H.Merge.Aborted = _ => ui.Git.Statuses[SampleRepository.Root] = SampleRepository.Status();

        await ui.ClickAsync("Abort merge…");
        Assert.Equal("Abort the merge of main?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Empty(ui.Ui.H.Merge.AbortCalls);
        ui.Render("abort-merge-dialog", Theme(theme));

        await ui.ClickAsync(ui.Find<Button>("Abort merge"));
        await ui.UntilAsync(() => !ui.Ui.Operation.IsVisible);
        await ui.SettleAsync();

        Assert.Equal(GitOperationKind.Merge, Assert.Single(ui.Ui.H.Merge.AbortCalls));
        Assert.StartsWith("Merge aborted", ui.Ui.Overlay.Toast!.Message);
        Assert.Empty(ui.FindAll<Border>("Operation bar"));
        BindingErrors.AssertNone();
    }
}
