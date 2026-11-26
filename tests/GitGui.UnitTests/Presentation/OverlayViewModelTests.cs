using GitGui.App.ViewModels;
using GitGui.Application.Operations;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Dialogs (one at a time, awaitable, Esc/scrim), shortcut gating, and toasts (routing, replacement, timeout).</summary>
public sealed class OverlayViewModelTests
{
    private readonly Ui _ui = new();
    private readonly List<(TimeSpan Lifetime, TaskCompletionSource Done)> _timers = new();
    private readonly OverlayViewModel _overlay;

    public OverlayViewModelTests()
    {
        _overlay = new OverlayViewModel(_ui.State, (lifetime, token) =>
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            token.Register(() => done.TrySetCanceled(token));
            _timers.Add((lifetime, done));
            return done.Task;
        });
    }

    private static DialogViewModel Sample(string title = "Merge into main")
    {
        var dialog = new DialogViewModel(title) { Command = "git merge --no-ff topic" };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Merge", "merge", DialogButtonKind.Primary);
        return dialog;
    }

    [Fact]
    public async Task A_dialog_is_awaitable_and_returns_the_chosen_button()
    {
        var dialog = Sample();
        var result = _overlay.ShowAsync(dialog);

        Assert.True(_overlay.IsOpen);
        Assert.Same(dialog, _overlay.Dialog);
        dialog.Buttons[1].Command.Execute(null);

        Assert.Equal("merge", await result);
        Assert.False(_overlay.IsOpen);
        Assert.Null(_overlay.Dialog);
    }

    [Fact]
    public async Task Only_one_dialog_is_open_and_a_replaced_one_completes_as_dismissed()
    {
        var first = _overlay.ShowAsync(Sample("first"));
        var second = Sample("second");
        _ = _overlay.ShowAsync(second);

        Assert.Null(await first);
        Assert.Same(second, _overlay.Dialog);
    }

    [Fact]
    public async Task Esc_closes_the_dialog_first_then_the_toast()
    {
        _overlay.ShowToast(new ToastViewModel(ToastKind.Error, "Push failed"));
        var result = _overlay.ShowAsync(Sample());

        _overlay.DismissCommand.Execute(null);

        Assert.Null(await result);
        Assert.True(_overlay.HasToast);

        _overlay.DismissCommand.Execute(null);

        Assert.False(_overlay.HasToast);
        Assert.False(_overlay.DismissCommand.CanExecute(null));
    }

    [Fact]
    public void Window_shortcuts_are_ignored_while_a_dialog_is_open()
    {
        var ran = 0;
        var gated = _overlay.Gate(new CommunityToolkit.Mvvm.Input.RelayCommand(() => ran++));
        var changed = 0;
        gated.CanExecuteChanged += (_, _) => changed++;

        _ = _overlay.ShowAsync(Sample());
        Assert.False(gated.CanExecute(null));
        gated.Execute(null);
        Assert.Equal(0, ran);

        _overlay.DismissCommand.Execute(null);
        Assert.True(gated.CanExecute(null));
        gated.Execute(null);

        Assert.Equal(1, ran);
        Assert.Equal(2, changed);
    }

    [Fact]
    public void The_shells_shortcuts_are_gated_by_its_overlay()
    {
        _ = _ui.Overlay.ShowAsync(Sample());

        Assert.False(_ui.Shell.Shortcuts.ToggleSidebar.CanExecute(null));
        _ui.Shell.Shortcuts.ToggleSidebar.Execute(null);

        Assert.True(_ui.Sidebar.IsVisible);
    }

    [Fact]
    public void The_command_preview_updates_live()
    {
        var dialog = Sample();
        var raised = new List<string?>();
        dialog.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        dialog.Command = "git merge --squash topic";

        Assert.Contains(nameof(DialogViewModel.Command), raised);
        Assert.True(dialog.HasCommand);
    }

    [Fact]
    public async Task A_destructive_confirmation_names_the_loss_shows_the_command_and_offers_the_action()
    {
        var dialog = DialogViewModel.Destructive(
            "Abort this merge?", "The conflict resolutions you've made will be lost.", "git merge --abort", "Abort merge");

        Assert.True(dialog.IsDanger);
        Assert.Equal(CalloutKind.Danger, Assert.Single(dialog.Callouts).Kind);
        Assert.Equal("git merge --abort", dialog.Command);
        var action = dialog.Buttons.Last();
        Assert.True(action.IsDanger);
        Assert.True(action.Command.CanExecute(null));

        var result = _overlay.ShowAsync(dialog);
        action.Command.Execute(null);
        Assert.Equal(DialogViewModel.Confirmed, await result);
    }

    [Theory]
    [InlineData(OperationStatus.Succeeded, false, ToastKind.Success)]
    [InlineData(OperationStatus.Succeeded, true, ToastKind.Warning)]
    [InlineData(OperationStatus.Rejected, false, ToastKind.Warning)]
    [InlineData(OperationStatus.Cancelled, false, ToastKind.Warning)]
    [InlineData(OperationStatus.Failed, false, ToastKind.Error)]
    public void Operation_messages_become_toasts_of_the_matching_kind(OperationStatus status, bool warning, ToastKind kind)
    {
        var outcome = status switch
        {
            OperationStatus.Succeeded => OperationOutcome.Succeeded("Fetch", "Fetched origin."),
            OperationStatus.Rejected => OperationOutcome.Rejected("Fetch", "Another operation is running."),
            OperationStatus.Cancelled => OperationOutcome.Cancelled("Fetch", "Fetch cancelled."),
            _ => OperationOutcome.Failed("Fetch", "Fetch failed.", "fatal: no remote")
        };

        _ui.State.Show(warning ? outcome.WithWarnings(["Preferences could not be saved."]) : outcome);

        var toast = Assert.IsType<ToastViewModel>(_overlay.Toast);
        Assert.Equal(kind, toast.Kind);
        Assert.Equal(outcome.Message, toast.Message);
        Assert.Equal(warning, toast.HasNote);
    }

    [Fact]
    public async Task A_toast_times_out_and_an_error_toast_stays()
    {
        _overlay.ShowToast(new ToastViewModel(ToastKind.Success, "Committed abc1234."));
        var (lifetime, done) = Assert.Single(_timers);
        Assert.Equal(TimeSpan.FromMilliseconds(2600), lifetime);

        done.SetResult();

        await Ui.UntilAsync(() => !_overlay.HasToast);

        _overlay.ShowToast(new ToastViewModel(ToastKind.Error, "Push failed"));
        Assert.Single(_timers);
        Assert.True(_overlay.HasToast);
    }

    [Fact]
    public async Task The_newest_toast_replaces_the_current_one_and_the_old_timer_cannot_close_it()
    {
        _overlay.ShowToast(new ToastViewModel(ToastKind.Success, "first"));
        _overlay.ShowToast(new ToastViewModel(ToastKind.Success, "second"));

        Assert.Equal("second", _overlay.Toast!.Message);
        Assert.True(_timers[0].Done.Task.IsCanceled);
        Assert.Equal("second", _overlay.Toast!.Message);

        await Task.Delay(20);
        Assert.Equal("second", _overlay.Toast!.Message);
        _timers[1].Done.SetResult();
        await Ui.UntilAsync(() => !_overlay.HasToast);
    }

    [Fact]
    public async Task Details_open_a_details_dialog_with_the_full_text()
    {
        _ui.State.Show(OperationOutcome.Failed("Push", "Push failed.", "remote: permission denied"));
        Assert.True(_overlay.ShowDetailsCommand.CanExecute(null));

        _overlay.ShowDetailsCommand.Execute(null);

        var dialog = Assert.IsType<DialogViewModel>(_overlay.Dialog);
        Assert.Equal("Push failed.", dialog.Subtitle);
        Assert.Contains("permission denied", Assert.IsType<DetailsBody>(dialog.Body).Text);
        Assert.True(_overlay.HasToast);

        dialog.Buttons.Single().Command.Execute(null);
        Assert.Equal("close", await dialog.Result);
    }

    [Fact]
    public void An_empty_message_makes_no_toast_and_a_reported_exception_makes_an_error_toast()
    {
        _ui.State.Show(OperationOutcome.Succeeded("Refresh", string.Empty));
        Assert.False(_overlay.HasToast);

        _ui.State.Report(new InvalidOperationException("boom"));

        Assert.True(_overlay.Toast!.IsError);
        Assert.True(_overlay.Toast.HasDetails);
    }

    [Fact]
    public async Task Disposing_stops_toasts_and_dismisses_an_open_dialog()
    {
        var result = _overlay.ShowAsync(Sample());

        _overlay.Dispose();
        _ui.State.Show(OperationOutcome.Succeeded("Fetch", "Fetched."));

        Assert.Null(await result);
        Assert.Null(_overlay.Toast);
    }
}
