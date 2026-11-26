using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The composer's Amend checkbox and the confirmation for a pushed commit.</summary>
public sealed class AmendTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync(bool pushed = false)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.LastCommit = new GitLastCommit(SampleRepository.Status().Branch.HeadId!, "Add transfer limit policy", "Refs LED-418.", DateTimeOffset.Now.AddHours(-3));
            if (pushed)
            {
                git.RemoteBranchesWithHead.Add("origin/" + SampleRepository.Branch);
            }
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.TypeAsync(ui.Find<TextBox>("Commit summary"), "My draft");
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Ticking_amend_shows_the_last_commit_and_amends_it(string theme)
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Amend");
        await ui.UntilAsync(() => ui.Ui.Commit.Amend.IsAmending);

        Assert.Equal("Add transfer limit policy", ui.Find<TextBox>("Commit summary").Text);
        Assert.StartsWith("Amending 3f2a91c · Add transfer limit policy (3 hours ago)", ui.Find<TextBlock>("Amending").Text, StringComparison.Ordinal);
        Assert.Equal("Amend 3f2a91c with 4 files", ui.Ui.Commit.CommitLabel);
        ui.Render("composer-amend", Theme(theme));
        BindingErrors.AssertNone();

        await ui.ClickAsync("Commit");
        await ui.UntilAsync(() => ui.Git.AmendCalls.Count == 1);
        Assert.Equal("Add transfer limit policy", ui.Git.AmendCalls[0].Summary);
        await ui.UntilAsync(() => !ui.Ui.Commit.Amend.IsAmending);
        Assert.Equal("My draft", ui.Find<TextBox>("Commit summary").Text);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_pushed_commit_asks_in_a_danger_dialog(string theme)
    {
        using var ui = await StartAsync(pushed: true);
        await ui.ClickAsync("Amend");
        await ui.UntilAsync(() => ui.Ui.Commit.Amend.IsAmending);

        await ui.ClickAsync("Commit");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        await ui.SettleAsync();
        Assert.True(ui.Ui.Overlay.Dialog!.IsDanger);
        ui.Render("amend-pushed-dialog", Theme(theme));

        await ui.ClickAsync("Amend anyway");
        await ui.UntilAsync(() => ui.Git.AmendCalls.Count == 1);
    }
}
