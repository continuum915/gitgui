using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.App.Commands;
using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Check connection" on one remote of the Identity panel (only on request; the result is shown, not saved):
/// "Authenticated as hubot", "Connected: …", or what went wrong with ssh's or Git's output.
/// </summary>
public sealed partial class RemoteCheckViewModel : ObservableObject
{
    private readonly Func<Task<ConnectionCheck>> _check;
    private readonly Action<ConnectionCheck> _checked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult), nameof(IsAccepted), nameof(IsRefused), nameof(ResultText), nameof(Details), nameof(HasDetails))]
    private ConnectionCheck? _result;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private bool _isChecking;

    public RemoteCheckViewModel(Func<Task<ConnectionCheck>> check, Action<ConnectionCheck> onChecked, bool signsInOverHttps, Action<Exception> report)
    {
        _check = check;
        _checked = onChecked;
        Note = signsInOverHttps ? "Over HTTPS the credential helper may open its own sign-in window." : null;
        CheckCommand = new AsyncActionCommand(_ => CheckAsync(), report);
    }

    public AsyncActionCommand CheckCommand { get; }

    public string ButtonText => IsChecking ? "Checking…" : "Check connection";

    public string? Note { get; }

    public bool HasNote => Note is not null;

    public bool HasResult => Result is not null;

    public bool IsAccepted => Result?.Accepted == true;

    public bool IsRefused => Result is { Accepted: false };

    public string? ResultText => Result?.Message;

    public string? Details => Result?.Details;

    public bool HasDetails => !string.IsNullOrEmpty(Details) && IsRefused;

    private async Task CheckAsync()
    {
        IsChecking = true;
        try
        {
            Result = await _check();
            _checked(Result);
        }
        finally
        {
            IsChecking = false;
        }
    }
}
