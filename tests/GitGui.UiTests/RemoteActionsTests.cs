using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Fetch / Pull / Push in the toolbar, their toasts, and the status bar's fetch time.</summary>
public sealed class RemoteActionsTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync(Action<GitGui.UnitTests.Support.FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Fetch_toasts_what_it_brought_in_and_the_status_bar_says_when(string theme)
    {
        using var ui = await StartAsync(git => git.FetchUpdates = 2);
        Assert.Equal("1", ui.Find<Border>("Commits to push").Child is TextBlock badge ? badge.Text : null); // the sample is 1 ahead
        Assert.Equal("Push", ui.Ui.Remote.PushLabel);

        await ui.ClickAsync("Fetch");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith("Fetched", StringComparison.Ordinal) == true);

        Assert.Equal("Fetched origin · 2 branches updated", ui.Ui.Overlay.Toast!.Message);
        Assert.Equal("origin · fetched just now", ui.Find<TextBlock>("Remote").Text);
        ui.Render("fetched", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_rejected_push_is_a_warning_toast_with_the_reason_and_details()
    {
        using var ui = await StartAsync(git => git.PushFailure = new GitCommandException(
            "Push was refused: the remote has commits you do not have. Nothing was changed. Pull, then push again, or force push to replace them.",
            new GitCommandResult(1, "", " ! [rejected]        feature/transfer-limits -> feature/transfer-limits (fetch first)"),
            isRefusal: true));

        await ui.ClickAsync("Push");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is not null && ui.Ui.Overlay.Toast.Message.StartsWith("Push was refused", StringComparison.Ordinal));

        Assert.False(ui.Ui.Overlay.Toast!.IsError);
        Assert.True(ui.Ui.Overlay.Toast.HasDetails);
        ui.Render("push-refused", ThemeVariant.Dark);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_push_cancelled_after_sending_everything_toasts_with_fetch(string theme)
    {
        using var ui = await StartAsync();
        ui.Git.RemoteHook = new GitGui.UnitTests.Support.RemoteHold(
            new GitProgress("Writing objects", 100) { Done = 3, Total = 3, Transferred = "8.61 MiB", Rate = "35.47 MiB/s" },
            new GitProgress("Resolving deltas", 66) { Done = 2, Total = 3, Remote = true, RemoteName = "origin" }).HoldAsync;

        await ui.ClickAsync("Push");
        await ui.UntilAsync(() => ui.Find<TextBlock>("Running operation").Text == "Push · origin: Resolving deltas 66% (2/3)");
        await ui.ClickAsync("Cancel");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.HasAction == true);

        Assert.Equal("Push was cancelled after sending everything. It may already be on origin; Fetch to check.", ui.Ui.Overlay.Toast!.Message);
        Assert.True(ui.Ui.Overlay.Toast.IsWarning);
        Assert.Equal("Fetch", ui.Ui.Overlay.Toast.Action!.Label);
        Assert.Empty(ui.FindAll<StackPanel>("Busy"));
        ui.Render("push-cancelled-fetch", Theme(theme));

        ui.Git.RemoteHook = null;
        await ui.ClickAsync("Toast action");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith("Fetched", StringComparison.Ordinal) == true);
        BindingErrors.AssertNone();
    }

    // No placeholder until pull requests are built.
    [AvaloniaFact]
    public async Task There_is_no_pull_request_button_until_pull_requests_exist()
    {
        using var ui = await StartAsync();

        Assert.Empty(ui.FindAll<Control>("Pull request"));
    }
}
