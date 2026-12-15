using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>Switching with local changes in the way: "Your changes are in the way", and Settings → General's without asking.</summary>
public sealed class SwitchStashDialogTests
{
    private const string Target = "spike/audit-trail";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    /// <summary>Every changed file of the sample also differs on the target, so all of them block; plus an untracked file that doesn't.</summary>
    private static Action<FakeGit> Blocked(Action<FakeGit>? more = null) => git =>
    {
        SampleRepository.Arrange(git);
        var status = SampleRepository.Status();
        git.Differing[$"refs/heads/{Target}"] = status.Files.Select(file => file.Path).ToArray();
        git.Statuses[SampleRepository.Root] = status with { Files = [.. status.Files, new("notes/scratch.md", null, GitFileState.Untracked, GitFileState.Untracked, false)] };
        more?.Invoke(git);
    };

    private static async Task SwitchFromPickerAsync(UiDriver ui)
    {
        await ui.ClickAsync("Branches");
        await ui.UntilAsync(() => ui.Ui.BranchFilter.Local.Count > 0);
        await ui.TypeAsync(ui.Find<TextBox>("Filter branches"), "spk");
        await ui.PressAsync(Key.Enter);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_blocked_switch_asks_and_re_applying_switches(string theme)
    {
        using var ui = await UiDriver.StartAsync(Blocked());
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);

        await SwitchFromPickerAsync(ui);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is DialogViewModel { Body: SwitchBlockersBody });
        await ui.SettleAsync();
        Assert.True(ui.Find<Control>("Blocking files").IsEffectivelyVisible);
        Assert.True(ui.Find<CheckBox>("Stash untracked files").IsChecked);
        ui.Render("switch-stash-dialog", Theme(theme));

        await ui.ClickAsync("Stash untracked files");
        await ui.ClickAsync(ui.Find<Button>("Stash, switch and re-apply"));
        await ui.UntilAsync(() => ui.Git.SwitchCalls.Count == 1);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.Contains("re-applied", StringComparison.Ordinal) == true);

        Assert.Equal(Target, ui.Git.SwitchCalls[0]);
        Assert.Equal([true], ui.Ui.H.Stash.ReapplyCalls);
        Assert.False(Assert.Single(ui.Ui.H.Stash.PushCalls).IncludeUntracked);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task The_general_page_check_box_saves_the_setting()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        ui.Ui.Shell.Settings.OpenCommand.Execute(null);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Title == "Settings");

        await ui.ClickAsync("Stash blocked switch setting");
        await ui.UntilAsync(() => ui.Git.SavedStates.Count > 0 && ui.Git.SavedStates[^1].Settings!.StashBlockedSwitch);

        Assert.True(ui.Find<CheckBox>("Stash blocked switch setting").IsChecked);
        await ui.ClickAsync("Stash untracked on switch setting");
        await ui.UntilAsync(() => !ui.Git.SavedStates[^1].Settings!.StashUntrackedOnSwitch);
        Assert.False(ui.Find<CheckBox>("Stash untracked on switch setting").IsChecked);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task With_the_saved_setting_a_blocked_switch_re_applies_without_asking()
    {
        using var ui = await UiDriver.StartAsync(Blocked(git => git.State = git.State with { Settings = new AppSettings { StashBlockedSwitch = true } }));
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);

        await SwitchFromPickerAsync(ui);
        await ui.UntilAsync(() => ui.Git.SwitchCalls.Count == 1);

        Assert.Null(ui.Ui.Overlay.Dialog);
        Assert.Equal([true], ui.Ui.H.Stash.ReapplyCalls);
    }
}
