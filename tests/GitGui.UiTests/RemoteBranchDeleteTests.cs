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
/// "Delete on origin…" on a sidebar REMOTES row (right-click, Shift+F10), the danger dialog
/// with the loss and the default-branch warning, and the toasts' Stop tracking and Fetch.
/// </summary>
public sealed class RemoteBranchDeleteTests
{
    private const string FxRates = "origin/" + SampleRepository.RemoteOnly;

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync(Action<FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Remotes.Count == 1);
        await ui.SettleAsync();
        return ui;
    }

    private static RemoteBranchDeleteForm? Form(UiDriver ui) => ui.Ui.Overlay.Dialog?.Body as RemoteBranchDeleteForm;

    private static List<string?> Headers(ContextMenu menu) =>
        menu.Items.OfType<MenuItem>().Where(item => item.IsVisible).Select(item => item.Header?.ToString()).ToList();

    private static async Task OpenDialogFromKeyboardAsync(UiDriver ui, string fullName)
    {
        var row = ui.Find<Button>(fullName);
        row.Focus();
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);
        Assert.True(row.ContextMenu!.IsOpen);
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => Form(ui) is { IsLoading: false });
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_row_menu_opens_the_dialog_with_the_loss_and_the_delete_runs(string theme)
    {
        using var ui = await StartAsync(git => git.LoseOnDelete("refs/remotes/" + FxRates, 12));

        // Right-click, as a mouse user would.
        var row = ui.Find<Button>(FxRates);
        var point = row.TranslatePoint(new Point(row.Bounds.Width / 3, row.Bounds.Height / 2), ui.Window)!.Value;
        ui.Window.MouseMove(point);
        ui.Window.MouseDown(point, MouseButton.Right);
        ui.Window.MouseUp(point, MouseButton.Right);
        await ui.SettleAsync();
        var menu = row.ContextMenu!;
        Assert.True(menu.IsOpen);
        Assert.Equal(["Delete on origin…"], Headers(menu));
        Assert.True(ui.Find<MenuItem>("Delete on remote").IsEffectivelyEnabled);
        ui.Render("remote-branch-row-menu", Theme(theme));
        menu.Close();
        await ui.SettleAsync();

        // Shift+F10 on the row, then the item.
        await OpenDialogFromKeyboardAsync(ui, FxRates);
        Assert.Equal($"Delete {FxRates}?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.True(ui.Find<ContentControl>("Delete on remote loss").IsVisible);
        Assert.True(ui.Find<Border>("Commits only the remote branch has").IsVisible);
        Assert.Equal("and 2 more", ui.Find<TextBlock>("More commits only the remote branch has").Text);
        Assert.True(ui.Find<Border>("Command preview").IsVisible);
        Assert.Equal(["Cancel", "Delete on origin"], ui.Ui.Overlay.Dialog!.Buttons.Select(button => button.Label));
        ui.Render("remote-branch-delete-dialog", Theme(theme));

        await ui.ClickAsync(ui.Find<Button>("Delete on origin"));
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is { IsSuccess: true });
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Remotes.Single().Branches.Count == 2);
        Assert.Equal([("origin", SampleRepository.RemoteOnly, "7b19e2a0d1e2")], ui.Git.RemoteDeleteCalls);
        Assert.StartsWith($"Deleted {SampleRepository.RemoteOnly} on origin (it pointed at 7b19e2a0).", ui.Ui.Overlay.Toast!.Message);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_default_branch_is_warned_and_the_toast_offers_stop_tracking(string theme)
    {
        using var ui = await StartAsync();

        await OpenDialogFromKeyboardAsync(ui, "origin/main");
        Assert.Contains(ui.Ui.Overlay.Dialog!.Callouts, callout => callout.Kind == CalloutKind.Warn && callout.Text.StartsWith("main is origin's default branch.", StringComparison.Ordinal));
        Assert.Contains(ui.Ui.Overlay.Dialog.Callouts, callout => callout.IsInfo && callout.Text.EndsWith("The local main tracks it and stays; Stop tracking is offered afterwards.", StringComparison.Ordinal));
        ui.Render("remote-branch-delete-default", Theme(theme));

        await ui.ClickAsync(ui.Find<Button>("Delete on origin"));
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is { IsSuccess: true, HasAction: true });
        await ui.SettleAsync();
        Assert.Equal("Stop tracking", ui.Find<Button>("Toast action").Content);
        ui.Render("remote-branch-delete-stop-tracking", Theme(theme));

        await ui.ClickAsync("Toast action");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: BranchUpstreamForm });
        Assert.Equal("Upstream of main", ui.Find<TextBlock>("Dialog title").Text);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_push_since_the_last_fetch_is_a_warning_that_offers_fetch(string theme)
    {
        using var ui = await StartAsync(git => git.RemoteDeleteFailure = new GitCommandException(
            "Delete on origin was refused: the remote branch changed since you last fetched.",
            new GitCommandResult(1, "", $"To https://dev.azure.com/contoso/ledger/_git/ledger-service\n ! [rejected]        {SampleRepository.RemoteOnly} (stale info)\nerror: failed to push some refs"),
            isRefusal: true) { IsStaleLease = true });

        await OpenDialogFromKeyboardAsync(ui, FxRates);
        await ui.ClickAsync(ui.Find<Button>("Delete on origin"));
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is { IsWarning: true });
        await ui.SettleAsync();

        Assert.Equal($"Someone pushed to {FxRates} since the last fetch, so it was not deleted. Fetch to see the new commits, then decide again.", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal("Fetch", ui.Find<Button>("Toast action").Content);
        ui.Render("remote-branch-delete-stale", Theme(theme));

        await ui.ClickAsync("Toast action");
        await ui.UntilAsync(() => ui.Git.FetchCalls == 1);
        Assert.Equal(3, ui.Ui.SidebarLists.Remotes.Single().Branches.Count);
        BindingErrors.AssertNone();
    }
}
