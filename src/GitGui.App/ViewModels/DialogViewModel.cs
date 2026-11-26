using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

public enum DialogTone
{
    Info,
    Warning,
    Danger
}

public enum CalloutKind
{
    Info,
    Ok,
    Warn,
    Danger
}

public enum DialogButtonKind
{
    Secondary,
    Primary,
    Danger
}

/// <summary>A note inside a dialog (design §7): info, ok, warn or danger.</summary>
public sealed record Callout(CalloutKind Kind, string Text)
{
    public bool IsInfo => Kind == CalloutKind.Info;

    public bool IsOk => Kind == CalloutKind.Ok;

    public bool IsDanger => Kind == CalloutKind.Danger;

    public bool IsAlert => Kind is CalloutKind.Warn or CalloutKind.Danger;
}

/// <summary>A footer button; choosing it closes the dialog with <see cref="Result"/>.</summary>
public sealed class DialogButton
{
    internal DialogButton(DialogViewModel dialog, string label, string result, DialogButtonKind kind, Func<bool>? canChoose = null)
    {
        Label = label;
        Result = result;
        Kind = kind;
        Command = new RelayCommand(() => dialog.Close(result), () => canChoose?.Invoke() ?? true);
    }

    public string Label { get; }

    public string Result { get; }

    public DialogButtonKind Kind { get; }

    public bool IsPrimary => Kind == DialogButtonKind.Primary;

    public bool IsDanger => Kind == DialogButtonKind.Danger;

    public IRelayCommand Command { get; }
}

/// <summary>Body of the details dialog: selectable mono text the user can copy.</summary>
public sealed record DetailsBody(string Text);

/// <summary>
/// The shared dialog shell (design §7): header, optional body, callouts, the exact git command, and footer
/// buttons. Shown through <see cref="OverlayViewModel.ShowAsync"/>; the result is the chosen button's
/// <see cref="DialogButton.Result"/>, or null when dismissed (scrim, Esc, or replaced by another dialog).
/// Feature dialogs set <see cref="Body"/> to their own view model and update <see cref="Command"/> live.
/// </summary>
public sealed partial class DialogViewModel : ObservableObject
{
    public const string Confirmed = "confirm";

    private readonly TaskCompletionSource<string?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCommand))]
    private string? _command;

    /// <summary>The header icon's tone; a feature dialog may change it as its body changes (e.g. a merge preview with conflicts).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfo), nameof(IsWarning), nameof(IsDanger))]
    private DialogTone _tone;

    /// <summary>The header; a feature dialog may change it as its body changes (e.g. the branch a merge will bring in).</summary>
    [ObservableProperty]
    private string _title;

    public DialogViewModel(string title, DialogTone tone = DialogTone.Info)
    {
        _title = title;
        _tone = tone;
    }

    public event EventHandler? Closed;

    public bool IsInfo => Tone == DialogTone.Info;

    public bool IsWarning => Tone == DialogTone.Warning;

    public bool IsDanger => Tone == DialogTone.Danger;

    public string? Subtitle { get; init; }

    public object? Body { get; init; }

    /// <summary>Optional note at the left of the footer, e.g. "Plain force push is not offered."</summary>
    public string? Note { get; init; }

    /// <summary>The dialog's width and height limit; a few bodies (the plan editor) need more room than the default.</summary>
    public double Width { get; init; } = 560;

    public double MaxHeight { get; init; } = 620;

    public bool HasCommand => !string.IsNullOrEmpty(Command);

    public ObservableCollection<Callout> Callouts { get; } = new();

    public ObservableCollection<DialogButton> Buttons { get; } = new();

    public Task<string?> Result => _result.Task;

    public bool IsClosed => _result.Task.IsCompleted;

    /// <summary>
    /// A confirmation for a destructive action: says what will be lost, shows the command,
    /// and offers the action on a danger button. It warns; it never refuses.
    /// </summary>
    public static DialogViewModel Destructive(string title, string loss, string command, string action, string? subtitle = null)
    {
        var dialog = new DialogViewModel(title, DialogTone.Danger) { Subtitle = subtitle, Command = command };
        dialog.Callouts.Add(new Callout(CalloutKind.Danger, loss));
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton(action, Confirmed, DialogButtonKind.Danger);
        return dialog;
    }

    /// <summary>Adds a footer button; <paramref name="canChoose"/> disables it until true (call <see cref="RefreshButtons"/> when it may change).</summary>
    public DialogButton AddButton(string label, string result, DialogButtonKind kind = DialogButtonKind.Secondary, Func<bool>? canChoose = null)
    {
        var button = new DialogButton(this, label, result, kind, canChoose);
        Buttons.Add(button);
        return button;
    }

    public void RefreshButtons()
    {
        foreach (var button in Buttons)
        {
            button.Command.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Completes the dialog once; later calls are ignored.</summary>
    public void Close(string? result)
    {
        if (_result.TrySetResult(result))
        {
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }
}
