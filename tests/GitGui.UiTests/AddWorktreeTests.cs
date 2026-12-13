using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Add worktree from the repository list's "+" and from a branch row.</summary>
public sealed class AddWorktreeTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange, repositoryList: true);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.Worktrees.Rows.Count == 3 && ui.Ui.SidebarLists.Branches.Count == 4);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_plus_opens_the_dialog_and_adding_opens_the_new_worktree(string theme)
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Add a repository");
        await ui.ChooseAsync("Add a worktree");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: WorktreeAddForm });
        await ui.SettleAsync();
        Assert.Equal("ledger-service.audit-trail", ui.Find<TextBox>("Folder name").Text); // spike/audit-trail, the free local branch
        Assert.True(ui.Find<Button>("Add worktree").IsEffectivelyEnabled);
        ui.Render("add-worktree-dialog", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync("Add worktree");
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == @"C:\src\ledger-service.audit-trail");
        Assert.Equal([new GitWorktreeAdd(@"C:\src\ledger-service.audit-trail", "spike/audit-trail", WorktreeBranchMode.Existing)], ui.Git.Worktrees.AddCalls);
    }

    [AvaloniaFact]
    public async Task A_branch_rows_hover_action_preselects_it_and_a_held_branch_is_refused()
    {
        using var ui = await StartAsync();

        await ui.HoverAsync(ui.Find<Button>("Branch spike/audit-trail"));
        await ui.ClickAsync("Check out spike/audit-trail in a new worktree");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: WorktreeAddForm });
        var form = (WorktreeAddForm)ui.Ui.Overlay.Dialog!.Body!;
        Assert.Equal("spike/audit-trail", form.Selected?.Branch);

        await ui.TypeAsync(ui.Find<TextBox>("Branch"), "fix/rounding");
        Assert.Contains("is checked out in the worktree at", ui.Find<TextBlock>("Add worktree problem").Text);
        Assert.False(ui.Find<Button>("Add worktree").IsEffectivelyEnabled);
    }
}
