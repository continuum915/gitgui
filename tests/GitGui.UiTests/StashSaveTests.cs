using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The toolbar Stash button and its dialog.</summary>
public sealed class StashSaveTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_stash_dialog_shows_the_message_option_and_command(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.ClickAsync("Stash");

        Assert.Equal("Stash changes", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal($"WIP on {SampleRepository.Branch}", ui.Find<TextBox>("Stash message").PlaceholderText);
        Assert.True(ui.Find<CheckBox>("Include untracked files").IsChecked);
        await ui.TypeAsync(ui.Find<TextBox>("Stash message"), "half-done audit log export");
        await ui.SettleAsync();
        Assert.Equal("git stash push --include-untracked -m \"half-done audit log export\"", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("stash-dialog", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Stashing_lists_the_stash_and_empties_changes()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 1180);
        ui.Ui.H.Stash.Pushed = () => ui.Git.Statuses[SampleRepository.Root] = new GitRepositoryStatus(ui.Git.Statuses[SampleRepository.Root].Branch, [], false);
        Assert.True(ui.Find<Button>("Stash").IsEffectivelyEnabled);

        await ui.ClickAsync("Stash");
        await ui.TypeAsync(ui.Find<TextBox>("Stash message"), "audit log");
        await ui.ClickAsync(ui.FindAll<Button>("Stash").Last()); // the dialog's button, after the toolbar's
        await ui.UntilAsync(() => ui.Ui.Stashes.Count == 1 && ui.Ui.Changes.Working.Count == 0 && ui.Ui.Changes.Staged.Count == 0);
        await ui.SettleAsync();

        Assert.True(ui.Find<Button>("Stash audit log").IsEffectivelyVisible);
        Assert.StartsWith("Stashed ", ui.Ui.Overlay.Toast!.Message);
        Assert.False(ui.Find<Button>("Stash").IsEffectivelyEnabled); // nothing left to stash
        Assert.Equal("There is nothing to stash.", ToolTip.GetTip(ui.Find<Button>("Stash")));
    }
}
