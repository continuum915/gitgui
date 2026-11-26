using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>Apply and Drop on a stash row, and applying from the palette.</summary>
public sealed class StashRestoreTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    // Tall enough that STASHES, below branches, remotes and tags, is in view.
    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 1180);
        ui.Ui.H.Stash.Add(
            FakeStash.Make("WIP on fix/rounding", branch: "fix/rounding", date: DateTimeOffset.Now.AddDays(-2)),
            FakeStash.Make("half-done audit log export", date: DateTimeOffset.Now.AddMinutes(-40)));
        ui.Ui.Stashes.Reload();
        await ui.UntilAsync(() => ui.Ui.Stashes.Count == 2);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Hovering_a_stash_shows_apply_and_drop(string theme)
    {
        using var ui = await StartAsync();

        await ui.HoverAsync(ui.Find<Button>("Stash half-done audit log export"));

        Assert.True(ui.Find<Button>("Apply stash half-done audit log export").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("Drop stash half-done audit log export").IsEffectivelyVisible);
        Assert.Empty(ui.FindAll<Button>("Apply stash WIP on fix/rounding")); // only the hovered row shows its actions
        ui.Render("stash-row-hover", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Apply_on_the_row_restores_and_removes_the_stash()
    {
        using var ui = await StartAsync();

        await ui.HoverAsync(ui.Find<Button>("Stash half-done audit log export"));
        await ui.ClickAsync("Apply stash half-done audit log export");
        await ui.UntilAsync(() => ui.Ui.Stashes.Count == 1);
        await ui.SettleAsync();

        Assert.Equal((0, true), Assert.Single(ui.Ui.H.Stash.ApplyCalls));
        Assert.Equal("Restored 'half-done audit log export' · the stash was removed", ui.Ui.Overlay.Toast?.Message);
        Assert.Empty(ui.FindAll<Button>("Stash half-done audit log export"));
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Drop_asks_in_a_dialog_then_drops(string theme)
    {
        using var ui = await StartAsync();

        await ui.HoverAsync(ui.Find<Button>("Stash WIP on fix/rounding"));
        await ui.ClickAsync("Drop stash WIP on fix/rounding");
        await ui.SettleAsync();

        Assert.Equal("Drop stash WIP on fix/rounding?", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Empty(ui.Ui.H.Stash.DropCalls);
        ui.Render("stash-drop-dialog", Theme(theme));

        await ui.ClickAsync("Drop stash");
        await ui.UntilAsync(() => ui.Ui.Stashes.Count == 1);

        Assert.Equal(1, Assert.Single(ui.Ui.H.Stash.DropCalls));
        Assert.StartsWith("Dropped 'WIP on fix/rounding'", ui.Ui.Overlay.Toast?.Message);
    }

    [AvaloniaFact]
    public async Task The_palette_applies_a_stash()
    {
        using var ui = await StartAsync();

        await ui.PressAsync(Key.K, RawInputModifiers.Control);
        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "audit log");
        await ui.SettleAsync();
        Assert.Equal("Apply stash: half-done audit log export", ui.Ui.Palette.Rows.Single(row => row.IsHighlighted).Label);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Stashes.Count == 1);

        Assert.False(ui.Ui.Palette.IsOpen);
        Assert.Equal((0, true), Assert.Single(ui.Ui.H.Stash.ApplyCalls));
    }
}
