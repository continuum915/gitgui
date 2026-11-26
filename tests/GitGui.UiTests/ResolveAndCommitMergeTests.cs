using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>From a conflicted file to a committed merge, without a terminal.</summary>
public sealed class ResolveAndCommitMergeTests
{
    private const string Conflicted = "src/Ledger/Accounts/AccountService.cs";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static GitRepositoryStatus Merging(bool resolved)
    {
        var status = SampleRepository.Status();
        var file = resolved
            ? new GitFileStatus(Conflicted, null, GitFileState.Modified, GitFileState.Unmodified, false)
            : new GitFileStatus(Conflicted, null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true);
        return status with
        {
            Files = [file, .. status.Files.Skip(1)],
            HasConflicts = !resolved,
            InProgressOperation = GitOperationKind.Merge,
            Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "main" }
        };
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_conflict_is_marked_resolved_and_the_merge_committed(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        ui.Ui.H.Merge.Message = $"Merge branch 'main' into {SampleRepository.Branch}";
        ui.Git.IndexHook = _ => { ui.Git.Statuses[SampleRepository.Root] = Merging(resolved: true); return Task.CompletedTask; };
        ui.Git.CommitHook = _ => { ui.Git.Statuses[SampleRepository.Root] = SampleRepository.Status() with { Files = [] }; return Task.CompletedTask; };
        ui.Git.Statuses[SampleRepository.Root] = Merging(resolved: false); // the merge stops on a conflict
        await ui.Ui.H.Sessions.RefreshAsync();
        await ui.UntilAsync(() => ui.Ui.Commit.Summary.Length > 0 && ui.Ui.Changes.ConflictCount == 1);

        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Conflicts[0];
        await ui.SettleAsync();
        Assert.True(ui.Find<Button>("Mark resolved").IsEffectivelyEnabled);
        Assert.False(ui.Find<Button>("Commit merge").IsEffectivelyEnabled);
        ui.Render("conflict-mark-resolved", Theme(theme));

        await ui.ClickAsync("Mark resolved");
        await ui.UntilAsync(() => ui.Ui.Changes.ConflictCount == 0 && ui.Ui.Commit.Hint is null);
        await ui.SettleAsync();
        Assert.Equal("Commit merge", ui.Ui.Commit.CommitLabel);
        Assert.Equal($"Merge branch 'main' into {SampleRepository.Branch}", ui.Ui.Commit.Summary);
        Assert.True(ui.Find<Button>("Commit merge").IsEffectivelyEnabled);
        ui.Render("commit-merge", Theme(theme));

        await ui.ClickAsync("Commit merge"); // the bar's button puts the cursor in the summary
        ui.Ui.Commit.CommitCommand.Execute(null);
        await ui.UntilAsync(() => !ui.Ui.Operation.IsVisible);
        await ui.SettleAsync();

        Assert.StartsWith($"Merged main into {SampleRepository.Branch}", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal(string.Empty, ui.Ui.Commit.Summary);
        BindingErrors.AssertNone();
    }
}
