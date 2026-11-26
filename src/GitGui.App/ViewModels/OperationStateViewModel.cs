using GitGui.Application.Logging;
using GitGui.Application.Operations;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

public enum MessageSeverity
{
    None,
    Info,
    Warning,
    Error
}

/// <summary>An operation message as shown to the user (toast), captured when it was published.</summary>
/// <summary>The latest message for a toast. <paramref name="Action"/> is an optional follow-up offered on it (e.g. "Merge origin/main…").</summary>
public sealed record StatusNotice(MessageSeverity Severity, string Message, string? Warning, string? Details, ToastAction? Action = null)
{
    /// <summary>A second follow-up next to <see cref="Action"/> (toasts hold at most two).</summary>
    public ToastAction? SecondAction { get; init; }
}

/// <summary>Window-wide busy flag plus the most recent operation message, warnings, and details.</summary>
public sealed class OperationStateViewModel : ViewModelBase
{
    private readonly IOperationCoordinator _coordinator;
    private readonly IAppLog _log;
    private string _message = string.Empty;
    private string? _warning;
    private string? _details;
    private MessageSeverity _severity;
    private GitProgress? _progress;
    private ToastAction? _action;
    private ToastAction? _secondAction;

    public OperationStateViewModel(IOperationCoordinator coordinator, IAppLog? log = null)
    {
        _coordinator = coordinator;
        _log = log ?? NullAppLog.Instance;
        _coordinator.BusyChanged += OnBusyChanged;
    }

    /// <summary>Raised (on the UI context) when the busy flag changes, so commands can re-evaluate.</summary>
    public event EventHandler? IsBusyChanged;

    /// <summary>Raised for every message shown or error reported, including a repeat of the same text.</summary>
    public event EventHandler<StatusNotice>? Noticed;

    public bool IsBusy => _coordinator.IsBusy;

    /// <summary>
    /// The running operation's latest progress, when it reports any; cleared when it ends. A report after the end is ignored.
    /// The status bar's <see cref="OperationProgressViewModel"/> turns it into text, bar and tooltip.
    /// </summary>
    public GitProgress? Progress
    {
        get => _progress;
        set
        {
            if (value is null || IsBusy)
            {
                SetField(ref _progress, value);
            }
        }
    }

    public string Message
    {
        get => _message;
        private set => SetField(ref _message, value);
    }

    public string? Warning
    {
        get => _warning;
        private set => SetField(ref _warning, value);
    }

    public string? Details
    {
        get => _details;
        private set
        {
            SetField(ref _details, value);
            Raise(nameof(HasDetails));
        }
    }

    public MessageSeverity Severity
    {
        get => _severity;
        private set
        {
            SetField(ref _severity, value);
            Raise(nameof(IsError));
            Raise(nameof(IsWarning));
        }
    }

    public bool HasDetails => !string.IsNullOrWhiteSpace(_details);

    public bool IsError => _severity == MessageSeverity.Error;

    public bool IsWarning => _severity == MessageSeverity.Warning;

    /// <param name="action">A follow-up the toast offers as a button, or null.</param>
    /// <param name="secondAction">A second follow-up (toasts hold at most two), or null.</param>
    public void Show(OperationOutcome outcome, ToastAction? action = null, ToastAction? secondAction = null)
    {
        if (IsDisposed)
        {
            return;
        }

        (_action, _secondAction) = action is null ? (secondAction, null) : (action, secondAction);
        Message = outcome.Message;
        Details = outcome.Details;
        Warning = outcome.WarningList.Count == 0 ? null : string.Join(" ", outcome.WarningList);
        Severity = outcome.Status switch
        {
            OperationStatus.Succeeded => outcome.WarningList.Count == 0 ? MessageSeverity.Info : MessageSeverity.Warning,
            OperationStatus.Rejected or OperationStatus.Cancelled => MessageSeverity.Warning,
            _ => MessageSeverity.Error
        };
        Publish();
    }

    /// <summary>Last-resort reporting for an unexpected exception caught at a command boundary.</summary>
    public void Report(Exception exception)
    {
        if (IsDisposed)
        {
            return;
        }

        _log.Write(AppLogLevel.Error, $"Unexpected error at a command boundary: {exception}");
        (_action, _secondAction) = (null, null);
        Message = $"Unexpected error: {exception.Message}";
        Details = exception.ToString();
        Warning = null;
        Severity = MessageSeverity.Error;
        Publish();
    }

    private void Publish() => Noticed?.Invoke(this, new StatusNotice(_severity, _message, _warning, _details, _action) { SecondAction = _secondAction });

    public void Shutdown() => _coordinator.Shutdown();

    protected override void OnDisposed() => _coordinator.BusyChanged -= OnBusyChanged;

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        if (!IsBusy)
        {
            Progress = null;
        }

        Raise(nameof(IsBusy));
        IsBusyChanged?.Invoke(this, EventArgs.Empty);
    }
}
