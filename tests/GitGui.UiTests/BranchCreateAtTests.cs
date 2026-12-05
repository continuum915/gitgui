using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>
/// Create branch here… at the top of History's row menu (right-click and Shift+F10), the dialog
/// for a plain commit and for a row with a tag and a remote branch, and the switched toast.
/// </summary>
public sealed class BranchCreateAtTests
{
    private static readonly string Head = "3f2a91c".PadRight(40, '0');
    private static readonly string Shared = "b81d07e".PadRight(40, '0');

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    // History over the sample repository; the row with main and origin/main also gets the tag v2.5.0-rc1.
    private static async Task<UiDriver> HistoryAsync()
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            var index = git.Log.FindIndex(commit => commit.Id == Shared);
            git.Log[index] = git.Log[index] with { Refs = [.. git.Log[index].Refs, new GitCommitRef("v2.5.0-rc1", GitRefKind.Tag)] };
            git.Refs["refs/remotes/origin/main"] = Shared;
            git.Refs["refs/tags/v2.5.0-rc1"] = Shared;
        }, height: 1000);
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

    // Shift+F10 on the row, then the first item (Create branch here…).
    private static async Task OpenDialogAsync(UiDriver ui, int row)
    {
        var list = ui.Find<ListBox>("Commits");
        ui.Ui.History.SelectedCommit = ui.Ui.History.Commits[row];
        await ui.SettleAsync();
        list.ContainerFromIndex(row)!.Focus();
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);
        Assert.True(list.ContextMenu!.IsOpen);
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: BranchCreateAtForm });
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Create_branch_here_tops_the_row_menu_on_right_click(string theme)
    {
        using var ui = await HistoryAsync();

        var list = ui.Find<ListBox>("Commits");
        var row = list.ContainerFromIndex(2)!;
        var point = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), ui.Window)!.Value;
        ui.Window.MouseDown(point, MouseButton.Right);
        ui.Window.MouseUp(point, MouseButton.Right);
        await ui.SettleAsync();

        Assert.True(list.ContextMenu!.IsOpen);
        var items = list.ContextMenu.Items.Select(item => item is MenuItem menu ? menu.Header?.ToString() : "—").ToList();
        Assert.Equal(["Create branch here…", "Create tag…", "—", "Revert…", $"Reset {SampleRepository.Branch} to here…", "—"], items.Take(6));
        var create = ui.Find<MenuItem>("Create branch here");
        Assert.True(create.IsEffectivelyEnabled);
        ToolTip.SetPlacement(create, PlacementMode.Right);
        ToolTip.SetIsOpen(create, true);
        await ui.SettleAsync();
        ui.Render("history-create-branch-menu", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_plain_commit_creates_and_switches_from_the_keyboard(string theme)
    {
        using var ui = await HistoryAsync();
        await OpenDialogAsync(ui, 0);

        var dialog = ui.Ui.Overlay.Dialog!;
        Assert.Equal("Create branch at 3f2a91c0", dialog.Title);
        Assert.Empty(ui.FindAll<ItemsControl>("Start at")); // only a local branch on this row
        Assert.Empty(ui.FindAll<CheckBox>("Track the remote branch"));
        Assert.True(ui.Find<CheckBox>("Switch to it").IsChecked);
        Assert.False(ui.Find<Button>("Create branch").IsEffectivelyEnabled);
        var name = ui.Find<TextBox>("New branch name");
        await ui.UntilAsync(() => name.IsFocused);
        await ui.TypeAsync(name, "save/limit-check");
        await ui.SettleAsync();
        Assert.Equal("git switch --create save/limit-check --no-track 3f2a91c0", dialog.Command);
        ui.Render("branch-create-at-dialog", Theme(theme));

        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith("Created save/limit-check", StringComparison.Ordinal) == true);
        await ui.SettleAsync();

        Assert.StartsWith("Created save/limit-check at 3f2a91c0 and switched to it · your ", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal(("save/limit-check", BranchStart.Commit(Head), false, true), ui.Git.CreateAtCalls.Single());
        ui.Render("branch-create-at-toast", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_row_with_a_tag_and_a_remote_branch_offers_them_as_starts(string theme)
    {
        using var ui = await HistoryAsync();
        await OpenDialogAsync(ui, 2);

        var form = (BranchCreateAtForm)ui.Ui.Overlay.Dialog!.Body!;
        Assert.Equal(["b81d07e0 (this commit)", "v2.5.0-rc1", "origin/main"], form.Starts.Select(choice => choice.Text));
        Assert.NotNull(ui.Find<RadioButton>("Start at v2.5.0-rc1"));
        await ui.ClickAsync("Start at origin/main");
        await ui.SettleAsync();

        Assert.Equal("main", form.Name);
        Assert.Equal("A branch named 'main' already exists. Choose another name.", ui.Find<TextBlock>("Create branch problem").Text);
        var name = ui.Find<TextBox>("New branch name");
        name.Text = "main-copy";
        await ui.SettleAsync();
        Assert.True(ui.Find<CheckBox>("Track the remote branch").IsChecked);
        Assert.Equal("Track origin/main", ui.Find<CheckBox>("Track the remote branch").Content);
        Assert.Equal("git switch --create main-copy --track origin/main", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("branch-create-at-refs", Theme(theme));

        await ui.ClickAsync("Switch to it");
        await ui.ClickAsync("Create branch");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == $"Created main-copy at b81d07e0. You are still on {SampleRepository.Branch}.");
        Assert.Equal(("main-copy", BranchStart.Remote("origin/main"), true, false), ui.Git.CreateAtCalls.Single());
        BindingErrors.AssertNone();
    }
}
