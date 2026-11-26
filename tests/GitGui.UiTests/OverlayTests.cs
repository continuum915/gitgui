using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Application.Operations;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The dialog shell, callouts, command preview, toasts and their window behaviour.</summary>
public sealed class OverlayTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartSampleAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        ui.Ui.Overlay.CloseToastCommand.Execute(null); // the startup "Opened …" toast
        await ui.SettleAsync();
        return ui;
    }

    private static DialogViewModel SampleDialog()
    {
        var dialog = new DialogViewModel("Push was rejected", DialogTone.Warning)
        {
            Subtitle = "origin/feature/transfer-limits has commits your branch no longer has, because you rewrote history after pushing.",
            Command = "git push --force-with-lease origin feature/transfer-limits",
            Note = "Plain force push is not offered."
        };
        dialog.Callouts.Add(new Callout(CalloutKind.Info, "Force push with lease only goes through if origin still points where it was when you last fetched."));
        dialog.Callouts.Add(new Callout(CalloutKind.Ok, "No overlapping files. 3 commits, 5 files should merge cleanly."));
        dialog.Callouts.Add(new Callout(CalloutKind.Warn, "Likely conflicts in 2 files. Both branches changed them."));
        dialog.Callouts.Add(new Callout(CalloutKind.Danger, "The 2 commits replaced on origin will no longer be on the branch."));
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Force push with lease", "push", DialogButtonKind.Danger);
        return dialog;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_sample_dialog_renders_every_callout_the_command_and_both_button_kinds(string theme)
    {
        using var ui = await StartSampleAsync();

        _ = ui.Ui.Overlay.ShowAsync(SampleDialog());
        await ui.SettleAsync();

        Assert.Equal("Push was rejected", ui.Find<TextBlock>("Dialog title").Text);
        Assert.NotNull(ui.Find<Border>("Command preview"));
        Assert.Contains("danger", ui.Find<Button>("Force push with lease").Classes);
        ui.Render("dialog", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Choosing_a_button_returns_its_result_and_closes_the_dialog()
    {
        using var ui = await StartSampleAsync();
        var result = ui.Ui.Overlay.ShowAsync(SampleDialog());
        await ui.SettleAsync();

        await ui.ClickAsync("Force push with lease");

        Assert.Equal("push", await result);
        Assert.False(ui.Ui.Overlay.IsOpen);
    }

    [AvaloniaFact]
    public async Task Esc_and_a_scrim_click_close_the_dialog()
    {
        using var ui = await StartSampleAsync();

        var first = ui.Ui.Overlay.ShowAsync(SampleDialog());
        await ui.SettleAsync();
        await ui.PressAsync(Key.Escape);
        Assert.Null(await first);

        var second = ui.Ui.Overlay.ShowAsync(SampleDialog());
        await ui.SettleAsync();
        ui.Window.MouseDown(new Avalonia.Point(20, 600), MouseButton.Left);
        ui.Window.MouseUp(new Avalonia.Point(20, 600), MouseButton.Left);
        await ui.SettleAsync();
        Assert.Null(await second);
    }

    [AvaloniaFact]
    public async Task Shortcuts_are_ignored_while_a_dialog_is_open_and_opening_one_closes_popups()
    {
        using var ui = await StartSampleAsync();
        await ui.ClickAsync("Branches");
        Assert.True(ui.Ui.Branches.IsOpen);

        _ = ui.Ui.Overlay.ShowAsync(SampleDialog());
        await ui.SettleAsync();
        Assert.False(ui.Ui.Branches.IsOpen);

        var before = ui.Git.StatusCalls.Count;
        await ui.PressAsync(Key.F5);
        await ui.PressAsync(Key.B, RawInputModifiers.Control);

        Assert.Equal(before, ui.Git.StatusCalls.Count);
        Assert.True(ui.Ui.Sidebar.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData("success", "Dark")]
    [InlineData("success", "Light")]
    [InlineData("warning", "Dark")]
    [InlineData("warning", "Light")]
    [InlineData("error", "Dark")]
    [InlineData("error", "Light")]
    public async Task Each_toast_variant_renders(string variant, string theme)
    {
        using var ui = await StartSampleAsync();

        ui.Ui.State.Show(variant switch
        {
            "success" => OperationOutcome.Succeeded("Commit", "Committed 3f2a91c Validate daily transfer limit per account."),
            "warning" => OperationOutcome.Succeeded("Open", "Opened C:\\src\\ledger-service.limits.").WithWarnings(["Your preferences could not be saved: the disk is read-only."]),
            _ => OperationOutcome.Failed("Push", "Push failed: the remote rejected the update.", "! [rejected] feature/transfer-limits -> feature/transfer-limits (fetch first)")
        });
        await ui.SettleAsync();

        Assert.Equal(variant == "error", ui.FindAll<Button>("Toast details").Any());
        Assert.NotEmpty(ui.Find<TextBlock>("Toast message").Text!);
        ui.Render($"toast-{variant}", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Toast_details_open_a_details_dialog()
    {
        using var ui = await StartSampleAsync();
        ui.Ui.State.Show(OperationOutcome.Failed("Push", "Push failed.", "remote: permission denied"));
        await ui.SettleAsync();

        await ui.ClickAsync("Toast details");

        Assert.Equal("Details", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Contains("permission denied", ui.Find<TextBox>("Details text").Text);
        ui.Render("details-dialog", ThemeVariant.Dark);
    }
}
