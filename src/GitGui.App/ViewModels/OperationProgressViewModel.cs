using System.ComponentModel;
using System.Windows.Input;
using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The status bar's busy slot: "Fetch · Receiving objects
/// 42% (254/606) · 7.3 MiB at 14.5 MiB/s", the bar for the current phase's percent, the finished phases as a tooltip,
/// " · no response for 2 min" when Git has been quiet, and Cancel, which asks first while Pull is updating the user's files.
/// </summary>
public sealed class OperationProgressViewModel : ViewModelBase
{
    public const string StopTitle = "Stop updating your files?";
    public const string StopAnyway = "stop";

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private readonly IOperationCoordinator _coordinator;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly TimeProvider _time;
    private readonly ITimer _quiet;
    private readonly AsyncActionCommand _cancel;
    private GitProgressLog _log = new();
    private DateTimeOffset _lastReport;
    private DialogViewModel? _asking;

    public OperationProgressViewModel(IOperationCoordinator coordinator, OperationStateViewModel state, OverlayViewModel overlay, TimeProvider? time = null)
    {
        _coordinator = coordinator;
        _state = state;
        _overlay = overlay;
        _time = time ?? TimeProvider.System;
        _quiet = _time.CreateTimer(_ => RunOnUiContext(() => Raise(nameof(Text))), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _cancel = new AsyncActionCommand(_ => CancelAsync(), state.Report, _ => IsBusy);
        _state.PropertyChanged += OnStateChanged;
        _state.IsBusyChanged += OnBusyChanged;
        Restart();
    }

    public bool IsBusy => _coordinator.IsBusy;

    /// <summary>"Fetch" before Git reports anything; then "Fetch · origin: Compressing objects 40% (2/5)" and so on; empty when idle.</summary>
    public string Text
    {
        get
        {
            if (_coordinator.ActiveOperation is not { } operation)
            {
                return string.Empty;
            }

            var text = _state.Progress is { } progress ? $"{operation} · {progress}" : operation;
            var quiet = (int)((_time.GetUtcNow() - _lastReport) / Minute);
            return quiet > 0 ? $"{text} · no response for {quiet} min" : text;
        }
    }

    public bool HasPercent => _state.Progress?.Percent is not null;

    /// <summary>The current phase's percent; the bar restarts at each phase, as Git's own does.</summary>
    public int Percent => _state.Progress?.Percent ?? 0;

    /// <summary>"Counting objects: done · Compressing objects: done · Receiving objects 42%"; null before any report (no tooltip).</summary>
    public string? Tooltip => _log.Summary() is { Length: > 0 } summary ? summary : null;

    /// <summary>Stops the running operation; while Pull is updating the user's files it asks first.</summary>
    public ICommand CancelCommand => _cancel;

    /// <summary>The question asked before stopping Pull while it writes the user's files; "Keep going" is the safe answer.</summary>
    public static DialogViewModel StopDialog(GitProgress progress)
    {
        var dialog = new DialogViewModel(StopTitle, DialogTone.Warning);
        var counts = progress is { Done: { } done, Total: { } total } ? $" It has written {done} of {total} files so far." : string.Empty;
        dialog.Callouts.Add(new Callout(CalloutKind.Warn,
            "Pull is writing the new versions of your files. Stopping now leaves some files written and others not, " +
            "and Git will refuse to pull again until you clean up." + counts));
        dialog.AddButton("Keep going", "keep", DialogButtonKind.Primary);
        dialog.AddButton("Stop anyway", StopAnyway, DialogButtonKind.Danger);
        return dialog;
    }

    private async Task CancelAsync()
    {
        if (_state.Progress is { ChangesFiles: true } progress)
        {
            _asking = StopDialog(progress);
            var answer = await _overlay.ShowAsync(_asking);
            _asking = null;
            if (answer != StopAnyway || !IsBusy)
            {
                return;
            }
        }

        _coordinator.CancelActive();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OperationStateViewModel.Progress))
        {
            return;
        }

        if (_state.Progress is { } progress)
        {
            _log.Record(progress);
            Restart();
        }

        RaiseAll();
    }

    private void OnBusyChanged(object? sender, EventArgs e) => RunOnUiContext(() =>
    {
        if (IsBusy)
        {
            Restart();
        }
        else
        {
            _log = new GitProgressLog(); // the next run starts with no finished phases
            _quiet.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _asking?.Close(null); // the operation ended on its own; there is nothing left to stop
        }

        _cancel.RaiseCanExecuteChanged();
        Raise(nameof(IsBusy));
        RaiseAll();
    });

    // Each report (and the start) resets the quiet clock; the timer only re-reads the text once a minute after that.
    private void Restart()
    {
        _lastReport = _time.GetUtcNow();
        _quiet.Change(IsBusy ? Minute : Timeout.InfiniteTimeSpan, Minute);
    }

    private void RaiseAll()
    {
        Raise(nameof(Text));
        Raise(nameof(HasPercent));
        Raise(nameof(Percent));
        Raise(nameof(Tooltip));
    }

    protected override void OnDisposed()
    {
        _state.PropertyChanged -= OnStateChanged;
        _state.IsBusyChanged -= OnBusyChanged;
        _quiet.Dispose();
    }
}
