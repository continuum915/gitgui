using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;

namespace GitGui.App.ViewModels;

/// <summary>
/// The layer above the panes: at most one dialog at a time, and one toast (the newest replaces the current).
/// Every operation message becomes a toast. Esc closes the dialog first, then the toast. While a dialog is
/// open, window shortcuts obtained from <see cref="Gate"/> are ignored.
/// </summary>
public sealed class OverlayViewModel : ViewModelBase
{
    private readonly OperationStateViewModel _state;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly List<GatedCommand> _gated = new();
    private DialogViewModel? _dialog;
    private ToastViewModel? _toast;
    private CancellationTokenSource? _toastTimer;

    /// <param name="delay">Waits out a toast's lifetime; tests pass a controllable one.</param>
    public OverlayViewModel(OperationStateViewModel state, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _state = state;
        _delay = delay ?? Task.Delay;
        _state.Noticed += OnNoticed;
        DismissCommand = new RelayCommand(Dismiss, () => IsOpen || HasToast);
        CloseToastCommand = new RelayCommand(() => Toast = null);
        ShowDetailsCommand = new RelayCommand(ShowToastDetails, () => _toast?.HasDetails == true);
        RunToastActionCommand = new RelayCommand<ToastAction?>(RunToastAction, _ => _toast?.HasAction == true);
    }

    public DialogViewModel? Dialog
    {
        get => _dialog;
        private set
        {
            if (SetField(ref _dialog, value))
            {
                Raise(nameof(IsOpen));
                DismissCommand.NotifyCanExecuteChanged();
                _gated.ForEach(command => command.RaiseCanExecuteChanged());
            }
        }
    }

    public bool IsOpen => _dialog is not null;

    public ToastViewModel? Toast
    {
        get => _toast;
        private set
        {
            if (SetField(ref _toast, value))
            {
                Raise(nameof(HasToast));
                DismissCommand.NotifyCanExecuteChanged();
                ShowDetailsCommand.NotifyCanExecuteChanged();
                RunToastActionCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasToast => _toast is not null;

    /// <summary>Esc and scrim click: closes the dialog if one is open, otherwise the toast.</summary>
    public IRelayCommand DismissCommand { get; }

    public IRelayCommand CloseToastCommand { get; }

    public IRelayCommand ShowDetailsCommand { get; }

    /// <summary>A toast follow-up button: closes the toast and runs the action given (the first one when null).</summary>
    public IRelayCommand RunToastActionCommand { get; }

    /// <summary>Opens <paramref name="dialog"/> (closing any open one as dismissed) and waits for its result.</summary>
    public Task<string?> ShowAsync(DialogViewModel dialog)
    {
        _dialog?.Close(null);
        dialog.Closed += OnDialogClosed;
        Dialog = dialog;
        return dialog.Result;
    }

    /// <summary>Shows <paramref name="toast"/> in place of the current one and starts its timeout.</summary>
    public void ShowToast(ToastViewModel toast)
    {
        _toastTimer?.Cancel();
        Toast = toast;
        if (toast.Lifetime is { } lifetime)
        {
            _toastTimer = new CancellationTokenSource();
            _ = ExpireAsync(toast, lifetime, _toastTimer.Token);
        }
    }

    /// <summary>Wraps a window shortcut so it is ignored while a dialog is open.</summary>
    public ICommand Gate(ICommand command)
    {
        var gated = new GatedCommand(command, () => IsOpen);
        _gated.Add(gated);
        return gated;
    }

    private async Task ExpireAsync(ToastViewModel toast, TimeSpan lifetime, CancellationToken token)
    {
        try
        {
            await _delay(lifetime, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        RunOnUiContext(() =>
        {
            if (ReferenceEquals(_toast, toast))
            {
                Toast = null;
            }
        });
    }

    private void Dismiss()
    {
        if (_dialog is { } dialog)
        {
            dialog.Close(null);
        }
        else
        {
            Toast = null;
        }
    }

    private void ShowToastDetails()
    {
        if (_toast is not { Details: { } details } toast)
        {
            return;
        }

        var dialog = new DialogViewModel("Details", toast.IsError ? DialogTone.Danger : DialogTone.Warning)
        {
            Subtitle = toast.Message,
            Body = new DetailsBody(details)
        };
        dialog.AddButton("Close", "close", DialogButtonKind.Primary);
        _ = ShowAsync(dialog);
    }

    private void RunToastAction(ToastAction? chosen)
    {
        if ((chosen ?? _toast?.Action) is not { } action)
        {
            return;
        }

        Toast = null;
        if (action.Command.CanExecute(action.Parameter))
        {
            action.Command.Execute(action.Parameter);
        }
    }

    private void OnNoticed(object? sender, StatusNotice notice) => RunOnUiContext(() =>
    {
        if (ToastViewModel.From(notice) is { } toast)
        {
            ShowToast(toast);
        }
    });

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        var dialog = (DialogViewModel)sender!;
        dialog.Closed -= OnDialogClosed;
        if (ReferenceEquals(_dialog, dialog))
        {
            Dialog = null;
        }
    }

    protected override void OnDisposed()
    {
        _state.Noticed -= OnNoticed;
        _toastTimer?.Cancel();
        _dialog?.Close(null);
    }
}
