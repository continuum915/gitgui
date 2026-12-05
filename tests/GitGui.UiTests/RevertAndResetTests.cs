using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>History's row menu with Revert… and Reset…, the revert of a merge, the reset dialog and its Undo toast.</summary>
public sealed class RevertAndResetTests
{
    private static readonly string Head = "3f2a91c".PadRight(40, '0');
    private static readonly string Pushed = "91ac4d2".PadRight(40, '0');
    private static readonly string Merge = "5e7720b".PadRight(40, '0');

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> HistoryAsync()
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.Statuses[SampleRepository.Root] = AtHead(Head); // the log's first row is HEAD
        }, height: 1000);
        var merge = ui.Git.Log.Single(commit => commit.Id == Merge);
        ui.Git.Details[Merge] = new GitCommitDetails(merge, string.Empty,
        [
            new GitCommitFile("src/Ledger/Money/Rounding.cs", null, GitFileState.Modified) { Added = 18, Deleted = 6 },
            new GitCommitFile("tests/Ledger.Tests/RoundingTests.cs", null, GitFileState.Added) { Added = 42, Deleted = 0 },
        ]);
        var pushed = ui.Git.Log.Single(commit => commit.Id == Pushed);
        ui.Git.Details[Pushed] = new GitCommitDetails(pushed, string.Empty, [new GitCommitFile("src/Ledger/Accounts/TransferLimitOptions.cs", null, GitFileState.Added) { Added = 14, Deleted = 0 }]);
        foreach (var commit in ui.Git.Log.Where(commit => !ui.Git.Details.ContainsKey(commit.Id)))
        {
            ui.Git.Details[commit.Id] = new GitCommitDetails(commit, string.Empty, [new GitCommitFile("src/Ledger/Ledger.csproj", null, GitFileState.Modified) { Added = 1, Deleted = 1 }]);
        }

        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        await ui.PressAsync(Key.D2, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);
        await ui.SettleAsync();
        return ui;
    }

    private static async Task OpenMenuAsync(UiDriver ui, int row)
    {
        var list = ui.Find<ListBox>("Commits");
        ui.Ui.History.SelectedCommit = ui.Ui.History.Commits[row];
        await ui.SettleAsync();
        list.ContainerFromIndex(row)!.Focus();
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);
        Assert.True(list.ContextMenu!.IsOpen);
    }


    private static GitRepositoryStatus AtHead(string head) => SampleRepository.Status() with { Branch = SampleRepository.Status().Branch with { HeadId = head } };

    // Keyboard only, as the menu is its own popup: Down moves to the first item.
    private static async Task ChooseAsync(UiDriver ui, int item)
    {
        for (var i = 0; i < item; i++)
        {
            await ui.PressAsync(Key.Down);
        }

        await ui.PressAsync(Key.Enter);
    }

    private static async Task<T> DialogAsync<T>(UiDriver ui)
    {
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: T });
        await ui.SettleAsync();
        return (T)ui.Ui.Overlay.Dialog!.Body!;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_row_menu_has_the_commit_actions_above_the_edit_actions_and_dims_reset_on_head(string theme)
    {
        using var ui = await HistoryAsync();

        // Right-click the row, as a mouse user would; the menu opens at the pointer.
        var list = ui.Find<ListBox>("Commits");
        var row = list.ContainerFromIndex(0)!;
        var point = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), ui.Window)!.Value;
        ui.Window.MouseDown(point, MouseButton.Right);
        ui.Window.MouseUp(point, MouseButton.Right);
        await ui.SettleAsync();
        Assert.True(list.ContextMenu!.IsOpen);

        var items = ui.Find<ListBox>("Commits").ContextMenu!.Items.Select(item => item is MenuItem menu ? menu.Header?.ToString() : "—").ToList();
        Assert.Equal(["Create branch here…", "Create tag…", "—", "Revert…", $"Reset {SampleRepository.Branch} to here…", "—", "Reword…", "Squash into previous…", "Drop…", "—", "Edit commits from here…"], items);
        var reset = ui.Find<MenuItem>("Reset to here");
        Assert.False(reset.IsEffectivelyEnabled);
        Assert.Equal($"This is where {SampleRepository.Branch} already is", ToolTip.GetTip(reset));
        Assert.True(ui.Find<MenuItem>("Revert").IsEffectivelyEnabled);
        ToolTip.SetPlacement(reset, PlacementMode.Right); // beside the item, so the snapshot shows both
        ToolTip.SetIsOpen(reset, true);
        await ui.SettleAsync();
        ui.Render("commit-actions-menu", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Reverting_a_merge_confirms_with_the_first_parent_and_the_revert_this_revert_note(string theme)
    {
        using var ui = await HistoryAsync();
        ui.Ui.H.CommitActions.RevertPreview = id => new RevertPreview(new RebaseCommit(id, "Merge pull request #212 from fix/rounding"), Head, true, false)
        {
            MergedName = "fix/rounding"
        };

        await OpenMenuAsync(ui, 3);
        await ChooseAsync(ui, 3); // past Create branch here… and Create tag…
        var form = await DialogAsync<RevertForm>(ui);

        Assert.Equal("Revert 5e7720b Merge pull request #212 from fix/rounding?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal($"Undo the merge of fix/rounding into {SampleRepository.Branch}", ui.Find<TextBlock>("Revert merge line").Text);
        Assert.Equal("git revert --no-edit -m 1 5e7720b", ui.Ui.Overlay.Dialog!.Command);
        Assert.Equal(2, form.Files.Count);
        Assert.True(ui.Find<ContentControl>("Revert this revert note").IsEffectivelyVisible);
        Assert.Equal("No conflicts expected", ui.Find<TextBlock>("Revert check line").Text);
        ui.Render("revert-merge", Theme(theme));

        await ui.ClickAsync(ui.FindAll<Button>("Revert").Last());
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is not null);
        Assert.Equal(1, Assert.Single(ui.Ui.H.CommitActions.RevertCalls).Mainline);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_reset_dialog_in_mixed_then_the_hard_danger_form_with_backup_and_pushed_callout(string theme)
    {
        using var ui = await HistoryAsync();
        ui.Ui.H.CommitActions.ResetPreview = target => new ResetPreview(Head, target,
            [new RebaseCommit(Head, "Validate daily transfer limit per account"), new RebaseCommit(Pushed, "Introduce TransferLimitPolicy options")])
        {
            LeavingCount = 2,
            Unique = 1,
            Pushed = 1,
            Upstream = "origin/" + SampleRepository.Branch,
            LostPaths = ["src/Ledger/Accounts/AccountService.cs", "src/Ledger/appsettings.Development.json", "tests/Ledger.Tests/TransferTests.cs"],
            OverwrittenUntracked = ["src/Ledger/Accounts/TransferLimitOptions.cs"]
        };

        await OpenMenuAsync(ui, 2);
        await ChooseAsync(ui, 4);
        var form = await DialogAsync<ResetForm>(ui);

        Assert.Equal($"Reset {SampleRepository.Branch} to b81d07e Bump Npgsql to 8.0.4", ui.Find<TextBlock>("Dialog title").Text);
        Assert.True(ui.Find<RadioButton>("Keep changes unstaged").IsChecked);
        Assert.True(ui.Find<ContentControl>("Pushed commits warning").IsEffectivelyVisible);
        Assert.Equal("git reset --mixed b81d07e", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("reset-dialog-mixed", Theme(theme));

        await ui.ClickAsync(ui.Find<RadioButton>("Discard everything"));
        Assert.True(form.IsHard);
        Assert.True(ui.Find<CheckBox>("Back up my uncommitted changes").IsChecked);
        Assert.Equal("This discards the leaving commits' changes and your uncommitted changes in 3 files.", form.LossCallout!.Text);
        Assert.True(ui.Find<TextBlock>("Untracked files replaced").IsEffectivelyVisible);
        Assert.Equal(DialogTone.Danger, ui.Ui.Overlay.Dialog.Tone);
        Assert.Single(ui.FindAll<Button>("Reset and discard"));
        ui.Render("reset-dialog-hard", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_mixed_reset_offers_undo_and_force_push_on_its_toast(string theme)
    {
        using var ui = await HistoryAsync();
        ui.Ui.H.CommitActions.ResetPreview = target => new ResetPreview(Head, target, [new RebaseCommit(Head, "Validate daily transfer limit per account")])
        {
            LeavingCount = 1,
            Pushed = 1,
            Upstream = "origin/" + SampleRepository.Branch
        };
        ui.Ui.H.CommitActions.Moved = (_, head) =>
        {
            ui.Git.Statuses[SampleRepository.Root] = AtHead(head);
            var rest = ui.Git.Log.SkipWhile(commit => commit.Id != head).ToList();
            ui.Git.Log.Clear();
            ui.Git.Log.AddRange(rest);
        };

        await OpenMenuAsync(ui, 1);
        await ChooseAsync(ui, 4);
        await DialogAsync<ResetForm>(ui);
        await ui.ClickAsync(ui.FindAll<Button>("Reset").Last());
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.HasSecondAction == true);
        await ui.UntilAsync(() => ui.Ui.History.SelectedCommit?.Summary.Id == Pushed);
        await ui.SettleAsync();

        Assert.Equal($"Reset {SampleRepository.Branch} to 91ac4d2 · 1 commit left the branch", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal("Undo", ui.Find<Button>("Toast action").Content);
        Assert.Equal("Force push…", ui.Find<Button>("Toast second action").Content);
        ui.Render("reset-undo-toast", Theme(theme));
        BindingErrors.AssertNone();
    }
}
