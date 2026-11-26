using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GitGui.App.Views;
using GitGui.Domain.App;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The keyboard map, macOS command keys, and a keyboard-only walkthrough.</summary>
public sealed class KeyboardTests
{
    private static string? FocusedName(UiDriver ui)
    {
        var focused = ui.Window.FocusManager?.GetFocusedElement() as Visual;
        return focused?.GetSelfAndVisualAncestors().OfType<Control>()
            .Select(control => AutomationProperties.GetName(control))
            .FirstOrDefault(name => !string.IsNullOrEmpty(name));
    }

    // Presses Tab until focus is on (or inside) the control with that automation name.
    private static async Task TabToAsync(UiDriver ui, string name)
    {
        for (var i = 0; i < 150; i++)
        {
            if (FocusedName(ui) == name)
            {
                return;
            }

            await ui.PressAsync(Key.Tab);
        }

        Assert.Fail($"Tab never reached '{name}'; focus ended on '{FocusedName(ui)}'.");
    }

    [AvaloniaFact]
    public async Task Open_stage_commit_switch_and_view_history_with_the_keyboard_only()
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = new AppState(null, []); // start with no repository open
        });
        await ui.UntilAsync(() => ui.Ui.Bar.ShowsWelcome);

        // Open a repository: the welcome button, then type the path in the dialog and press Enter.
        await TabToAsync(ui, "Open a repository");
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.IsOpen);
        ui.Window.KeyTextInput(SampleRepository.Root);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == SampleRepository.WorkingCount);

        // Stage: into the unstaged list, pick a file with the arrows, Space.
        await TabToAsync(ui, "Unstaged changes");
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Space);
        await ui.UntilAsync(() => ui.Git.IndexCalls.Count == 1);
        Assert.Equal("stage", ui.Git.IndexCalls[0].Operation);

        // Commit: the summary box, type, Ctrl+Enter.
        await TabToAsync(ui, "Commit summary");
        ui.Window.KeyTextInput("Validate limits");
        await ui.PressAsync(Key.Enter, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Git.CommitCalls.Count == 1);

        // Switch branch: the toolbar's branch button, Enter, type a filter, Enter.
        await TabToAsync(ui, "Branches");
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Branches.IsOpen && ui.Ui.BranchFilter.Local.Count > 0);
        ui.Window.KeyTextInput("spike");
        await ui.SettleAsync();
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Git.SwitchCalls.Count == 1);
        Assert.Equal("spike/audit-trail", ui.Git.SwitchCalls[0]);

        // History: Ctrl+2, then into the list and onto a commit.
        await ui.PressAsync(Key.D2, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);
        await TabToAsync(ui, "Commits");
        await ui.PressAsync(Key.Down);
        await ui.UntilAsync(() => ui.Ui.History.SelectedCommit is not null);
    }

    [AvaloniaFact]
    public async Task On_macos_the_ctrl_shortcuts_become_cmd()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);

        PlatformKeys.Adapt(ui.Window, KeyModifiers.Meta); // what the macOS hotkey configuration asks for

        Assert.Contains(ui.Window.KeyBindings, binding => binding.Gesture.Equals(new KeyGesture(Key.B, KeyModifiers.Meta)));
        Assert.DoesNotContain(ui.Window.KeyBindings, binding => binding.Gesture.KeyModifiers.HasFlag(KeyModifiers.Control));
        Assert.Contains(ui.Window.KeyBindings, binding => binding.Gesture.Equals(new KeyGesture(Key.F5)));
        await ui.PressAsync(Key.B, RawInputModifiers.Meta);
        Assert.False(ui.Ui.Sidebar.IsVisible);
    }

    [Theory]
    [InlineData(Key.B, KeyModifiers.Control, KeyModifiers.Meta, KeyModifiers.Meta)]
    [InlineData(Key.K, KeyModifiers.Control | KeyModifiers.Shift, KeyModifiers.Meta, KeyModifiers.Meta | KeyModifiers.Shift)]
    [InlineData(Key.F5, KeyModifiers.None, KeyModifiers.Meta, KeyModifiers.None)]
    [InlineData(Key.B, KeyModifiers.Control, KeyModifiers.Control, KeyModifiers.Control)]
    public void Ctrl_maps_to_the_platform_command_key(Key key, KeyModifiers written, KeyModifiers command, KeyModifiers expected) =>
        Assert.Equal(new KeyGesture(key, expected), PlatformKeys.Map(new KeyGesture(key, written), command));
}
