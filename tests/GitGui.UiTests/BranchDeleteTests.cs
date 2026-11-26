using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>
/// Delete… from the row menu and the trash button reads the commits only the branch has
/// (loading state), then shows the plain dialog or the force delete dialog; a refused plain delete offers "Delete anyway…".
/// </summary>
public sealed class BranchDeleteTests
{
    private const string Spike = "spike/audit-trail";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync(Action<FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 4);
        await ui.SettleAsync();
        return ui;
    }

    private static BranchDeleteForm? Form(UiDriver ui) => ui.Ui.Overlay.Dialog?.Body as BranchDeleteForm;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Delete_from_the_row_menu_loads_shows_the_plain_dialog_and_a_refusal_offers_delete_anyway(string theme)
    {
        var held = new TaskCompletionSource();
        using var ui = await StartAsync(git =>
        {
            git.OnlyHereHook = token => held.Task.WaitAsync(token);
            git.DeleteFailure = new GitCommandException(
                $"Git did not delete '{Spike}', so nothing was changed. The usual reason is that it has commits that are not merged yet (into its upstream, or into the branch you are on). See Details for Git's reason.",
                new GitCommandResult(1, "", $"error: the branch '{Spike}' is not fully merged"),
                isRefusal: true);
        });

        // Shift+F10 on the row, then Delete… (the last item).
        var row = ui.Find<Button>($"Branch {Spike}");
        row.Focus();
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);
        Assert.True(row.ContextMenu!.IsOpen);
        await ui.PressAsync(Key.Down); // Rename…
        await ui.PressAsync(Key.Down); // Set upstream…
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => Form(ui) is { IsLoading: true });
        await ui.SettleAsync();

        Assert.Equal($"Delete branch {Spike}?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.True(ui.Find<StackPanel>("Reading the branch's commits").IsVisible);
        Assert.True(ui.Find<ProgressBar>("Reading").IsVisible);
        Assert.False(ui.Find<Button>("Delete branch").IsEffectivelyEnabled);
        Assert.Empty(ui.FindAll<Border>("Command preview"));
        ui.Render("branch-delete-loading", Theme(theme));

        held.SetResult();
        await ui.UntilAsync(() => Form(ui) is { IsLoading: false });
        await ui.SettleAsync();
        Assert.Equal($"git branch -d -- {Spike}", ui.Ui.Overlay.Dialog!.Command);
        Assert.True(ui.Find<Button>("Delete branch").IsEffectivelyEnabled);
        Assert.Empty(ui.FindAll<StackPanel>("Reading the branch's commits"));
        Assert.True(ui.Find<Border>("Command preview").IsVisible);
        ui.Render("branch-delete-dialog", Theme(theme));

        await ui.ClickAsync(ui.Find<Button>("Delete branch"));
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is { IsWarning: true, HasAction: true });
        await ui.SettleAsync();
        Assert.Equal("Delete anyway…", ui.Find<Button>("Toast action").Content);
        Assert.Equal([Spike], ui.Git.DeleteCalls);
        ui.Render("branch-delete-anyway-toast", Theme(theme));

        await ui.ClickAsync("Toast action");
        await ui.UntilAsync(() => Form(ui) is { IsLoading: false, IsForce: true });
        await ui.SettleAsync();
        Assert.Equal($"Force delete {Spike}?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal($"git branch -D -- {Spike}", ui.Ui.Overlay.Dialog!.Command);
        await ui.ClickAsync(ui.Find<Button>("Force delete"));
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 3);
        Assert.Equal([Spike], ui.Git.ForceDeleteCalls);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_trash_button_shows_the_force_dialog_with_ten_commits_and_n_more_then_deletes(string theme)
    {
        using var ui = await StartAsync(git => git.LoseOnDelete(Spike, 22));

        await ui.HoverAsync(ui.Find<Button>($"Branch {Spike}"));
        await ui.ClickAsync($"Delete branch {Spike}");
        await ui.UntilAsync(() => Form(ui) is { IsLoading: false });
        await ui.SettleAsync();

        Assert.Equal($"Force delete {Spike}?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal("These 22 commits are on no other branch, tag or remote branch. Deleting the branch leaves them unreachable.", Form(ui)!.LossCallout!.Text);
        Assert.True(ui.Find<ContentControl>("Force delete loss").IsVisible);
        Assert.True(ui.Find<Border>("Commits that become unreachable").IsVisible);
        Assert.Equal("and 12 more", ui.Find<TextBlock>("More unreachable commits").Text);
        Assert.Equal($"git branch -D -- {Spike}", ui.Ui.Overlay.Dialog!.Command);
        Assert.Equal(["Cancel", "Force delete"], ui.Ui.Overlay.Dialog.Buttons.Select(button => button.Label));
        ui.Render("branch-force-delete-dialog", Theme(theme));

        await ui.ClickAsync(ui.Find<Button>("Force delete"));
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is { IsSuccess: true });
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 3);

        Assert.StartsWith($"Deleted branch {Spike} (it pointed at 0d3c5e80; 22 commits now unreachable). To get it back, run: git branch {Spike} 0d3c5e80d1e2", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal([Spike], ui.Git.ForceDeleteCalls);
        Assert.Empty(ui.Git.DeleteCalls);
        BindingErrors.AssertNone();
    }
}
