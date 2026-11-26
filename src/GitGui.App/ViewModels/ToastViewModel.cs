using System.Windows.Input;

namespace GitGui.App.ViewModels;

/// <summary>A follow-up a toast offers as a button, such as "Merge origin/main…" after a diverged pull.</summary>
public sealed record ToastAction(string Label, ICommand Command, object? Parameter = null);

public enum ToastKind
{
    Success,
    Warning,
    Error
}

/// <summary>One toast. Errors stay until dismissed; the rest time out.</summary>
public sealed class ToastViewModel
{
    public ToastViewModel(ToastKind kind, string message, string? note = null, string? details = null)
    {
        Kind = kind;
        Message = message;
        Note = string.IsNullOrWhiteSpace(note) ? null : note;
        Details = string.IsNullOrWhiteSpace(details) ? null : details;
    }

    public ToastKind Kind { get; }

    public string Message { get; }

    /// <summary>A second line, e.g. warnings that came with a successful result.</summary>
    public string? Note { get; }

    public string? Details { get; }

    public ToastAction? Action { get; init; }

    /// <summary>A second follow-up next to <see cref="Action"/> (at most two).</summary>
    public ToastAction? SecondAction { get; init; }

    public bool HasAction => Action is not null;

    public bool HasSecondAction => SecondAction is not null;

    public bool HasNote => Note is not null;

    public bool HasDetails => Details is not null;

    public bool IsSuccess => Kind == ToastKind.Success;

    public bool IsWarning => Kind == ToastKind.Warning;

    public bool IsError => Kind == ToastKind.Error;

    /// <summary>How long it stays up; null means until dismissed. A toast offering an action stays, so there is time to use it.</summary>
    public TimeSpan? Lifetime => Action is not null ? null : Kind switch
    {
        ToastKind.Success => TimeSpan.FromMilliseconds(2600),
        // Long enough to read the warning and reach "Details".
        ToastKind.Warning => TimeSpan.FromSeconds(6),
        _ => null
    };

    /// <summary>Maps the window's latest operation message onto a toast; null when there is nothing to say.</summary>
    public static ToastViewModel? From(StatusNotice notice)
    {
        if (string.IsNullOrWhiteSpace(notice.Message) && notice.Warning is null)
        {
            return null;
        }

        var kind = notice.Severity switch
        {
            MessageSeverity.Error => ToastKind.Error,
            MessageSeverity.Warning => ToastKind.Warning,
            _ => ToastKind.Success
        };
        var message = string.IsNullOrWhiteSpace(notice.Message) ? notice.Warning! : notice.Message;
        var note = string.IsNullOrWhiteSpace(notice.Message) ? null : notice.Warning;
        return new ToastViewModel(kind, message, note, notice.Details) { Action = notice.Action, SecondAction = notice.SecondAction };
    }
}
