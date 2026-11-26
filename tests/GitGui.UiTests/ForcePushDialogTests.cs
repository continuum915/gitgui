using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>From a refused push to the force push dialog, and plain force.</summary>
public sealed class ForcePushDialogTests
{
    private static readonly string Upstream = "origin/" + SampleRepository.Branch;

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static Task<UiDriver> StartAsync() => UiDriver.StartAsync(git =>
    {
        SampleRepository.Arrange(git);
        git.Refs["refs/remotes/" + Upstream] = "91ac4d20d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";
        git.Overwritten.Add(new GitCommitSummary("91ac4d20d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6", "Introduce TransferLimitPolicy options", "Mara Okafor", DateTimeOffset.Now.AddHours(-24), ["5e7720b"]));
        git.PushFailure = new GitCommandException(
            "Push was refused: the remote has commits you do not have. Nothing was changed. Pull, then push again, or force push to replace them.",
            new GitCommandResult(1, "", $" ! [rejected]        {SampleRepository.Branch} -> {SampleRepository.Branch} (non-fast-forward)"),
            isRefusal: true);
    });

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_refused_push_leads_to_the_force_push_dialog(string theme)
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Push");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.HasAction == true);
        Assert.Equal("Force push…", ui.Find<Button>("Toast action").Content);
        await ui.ClickAsync("Toast action");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: ForcePushForm });
        await ui.SettleAsync();

        Assert.Equal($"Force push {SampleRepository.Branch} to {Upstream}", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal($"This commit on {Upstream} will be removed from the remote:", ui.Find<TextBlock>("Force push header").Text);
        Assert.True(ui.Find<Border>("Commits to be replaced").IsEffectivelyVisible);
        ui.Render("force-push-dialog", Theme(theme));

        await ui.ClickAsync("Plain force");
        Assert.Equal(DialogTone.Danger, ui.Ui.Overlay.Dialog!.Tone);
        Assert.StartsWith("git push --force origin", ui.Ui.Overlay.Dialog.Command);
        ui.Render("force-push-dialog-plain", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task The_push_menu_offers_force_push()
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("More push options");
        await ui.UntilAsync(() => ui.FindAll<MenuItem>("Force push…").Any());

        var item = ui.Find<MenuItem>("Force push…");
        Assert.Equal($"Force push {SampleRepository.Branch} to {Upstream}…", item.Header);
        Assert.True(item.IsEffectivelyEnabled);
        BindingErrors.AssertNone();
    }
}
