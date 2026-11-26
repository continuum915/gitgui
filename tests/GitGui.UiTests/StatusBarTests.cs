using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The status bar (idle and busy with Cancel) and how errors reach the user.</summary>
public sealed class StatusBarTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartSampleAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Idle_bar_shows_branch_counts_summary_path_and_remote(string theme)
    {
        using var ui = await StartSampleAsync();

        Assert.Equal(SampleRepository.Branch, ui.Find<TextBlock>("Status branch").Text);
        Assert.True(ui.Find<StackPanel>("Ahead and behind").IsEffectivelyVisible);
        Assert.Equal("6 changed files · 4 with staged changes", ui.Find<TextBlock>("Change summary").Text);
        Assert.Equal("origin", ui.Find<TextBlock>("Remote").Text);
        Assert.Empty(ui.FindAll<StackPanel>("Busy"));
        ui.Render("status-idle", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Busy_bar_shows_progress_the_operation_and_cancel(string theme)
    {
        using var ui = await StartSampleAsync();
        ui.Git.FetchHook = token => Task.Delay(Timeout.Infinite, token);

        var fetch = ui.Ui.Remote.FetchCommand.ExecuteAsync(null);
        await ui.UntilAsync(() => ui.Ui.State.IsBusy);

        Assert.Equal("Fetch", ui.Find<TextBlock>("Running operation").Text);
        ui.Render("status-busy", Theme(theme));

        await ui.ClickAsync("Cancel");
        await fetch;
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.IsWarning == true);
        Assert.Empty(ui.FindAll<StackPanel>("Busy"));
    }

    // Starts a fetch (or pull) that Git holds after the given reports, and waits until the bar shows the last one.
    private static async Task<Task> HoldAsync(UiDriver ui, GitGui.App.Commands.AsyncActionCommand command, string text, params GitProgress[] reports)
    {
        ui.Git.RemoteHook = new RemoteHold(reports).HoldAsync;
        var running = command.ExecuteAsync(null);
        await ui.UntilAsync(() => ui.Find<TextBlock>("Running operation").Text == text);
        return running;
    }

    private static async Task CancelAsync(UiDriver ui, Task running)
    {
        ui.Ui.H.Coordinator.CancelActive();
        await running;
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Receiving_shows_counts_size_and_rate_with_the_finished_phases_on_hover(string theme)
    {
        using var ui = await StartSampleAsync();
        var fetch = await HoldAsync(ui, ui.Ui.Remote.FetchCommand, "Fetch · Receiving objects 42% (254/606) · 7.3 MiB at 14.5 MiB/s",
            new GitProgress("Counting objects", 100) { Done = 607, Total = 607, Remote = true, RemoteName = "origin" },
            new GitProgress("Compressing objects", 100) { Done = 5, Total = 5, Remote = true, RemoteName = "origin" },
            new GitProgress("Receiving objects", 42) { Done = 254, Total = 606, Transferred = "7.31 MiB", Rate = "14.47 MiB/s" });

        var bar = ui.Find<StackPanel>("Busy").GetLogicalDescendants().OfType<ProgressBar>().Single();
        Assert.False(bar.IsIndeterminate);
        Assert.Equal(42, bar.Value);
        var text = ui.Find<TextBlock>("Running operation");
        Assert.Equal("Counting objects: done · Compressing objects: done · Receiving objects 42%", ToolTip.GetTip(text));
        ui.Render("status-progress-receiving", Theme(theme));
        ToolTip.SetPlacement(text, PlacementMode.Top);
        ToolTip.SetIsOpen(text, true);
        await ui.SettleAsync();
        ui.Render("status-progress-tooltip", Theme(theme));

        await CancelAsync(ui, fetch);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_server_phase_without_a_percent_names_the_remote_and_the_bar_runs_on(string theme)
    {
        using var ui = await StartSampleAsync();
        var fetch = await HoldAsync(ui, ui.Ui.Remote.FetchCommand, "Fetch · origin: Analyzing objects…",
            new GitProgress("Analyzing objects…", null) { Remote = true, RemoteName = "origin" });

        Assert.True(ui.Find<StackPanel>("Busy").GetLogicalDescendants().OfType<ProgressBar>().Single().IsIndeterminate);
        ui.Render("status-progress-remote-phase", Theme(theme));

        await CancelAsync(ui, fetch);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task After_a_quiet_minute_the_bar_says_no_response(string theme)
    {
        using var ui = await StartSampleAsync();
        var fetch = await HoldAsync(ui, ui.Ui.Remote.FetchCommand, "Fetch · Receiving objects 42% (254/606)", RemoteHold.Receiving);

        ui.Ui.Time.Advance(TimeSpan.FromMinutes(2));
        await ui.SettleAsync();

        Assert.Equal("Fetch · Receiving objects 42% (254/606) · no response for 2 min", ui.Find<TextBlock>("Running operation").Text);
        ui.Render("status-progress-no-response", Theme(theme));

        await CancelAsync(ui, fetch);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Cancel_while_pull_updates_files_asks_first(string theme)
    {
        using var ui = await StartSampleAsync();
        var pull = await HoldAsync(ui, ui.Ui.Remote.PullCommand, "Pull · Updating your files 18% (1081/6004)", RemoteHold.Receiving, RemoteHold.UpdatingFiles);

        await ui.ClickAsync("Cancel");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);

        Assert.Equal("Stop updating your files?", ui.Ui.Overlay.Dialog!.Title);
        Assert.NotNull(ui.Find<Button>("Keep going"));
        ui.Render("status-stop-updating-files", Theme(theme));

        await ui.ClickAsync("Keep going");
        Assert.True(ui.Ui.State.IsBusy);
        await ui.ClickAsync("Cancel");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        await ui.ClickAsync("Stop anyway");
        await pull;
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith("Pull was stopped while updating your files.", StringComparison.Ordinal) == true);
        Assert.Empty(ui.FindAll<StackPanel>("Busy"));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task An_unexpected_error_shows_an_error_toast_whose_details_open_a_dialog(string theme)
    {
        using var ui = await StartSampleAsync();

        ui.Ui.State.Report(new InvalidOperationException("Unable to create 'index.lock': File exists."));
        await ui.SettleAsync();
        ui.Render("status-error-toast", Theme(theme));

        await ui.ClickAsync("Toast details");
        Assert.Contains("index.lock", ui.Find<TextBox>("Details text").Text);
        Assert.NotNull(ui.Find<Button>("Copy details"));
        ui.Render("status-details-dialog", Theme(theme));
        BindingErrors.AssertNone();
    }
}
