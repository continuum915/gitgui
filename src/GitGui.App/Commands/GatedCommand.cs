using System.Windows.Input;

namespace GitGui.App.Commands;

/// <summary>
/// A window shortcut that does nothing while <see cref="IsBlocked"/> says so (a dialog is open), and
/// otherwise forwards to the real command. Owners call <see cref="RaiseCanExecuteChanged"/> when the gate moves.
/// </summary>
public sealed class GatedCommand : ICommand
{
    private readonly ICommand _inner;
    private readonly Func<bool> _isBlocked;

    public GatedCommand(ICommand inner, Func<bool> isBlocked)
    {
        _inner = inner;
        _isBlocked = isBlocked;
        _inner.CanExecuteChanged += (_, _) => RaiseCanExecuteChanged();
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsBlocked => _isBlocked();

    public bool CanExecute(object? parameter) => !_isBlocked() && _inner.CanExecute(parameter);

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            _inner.Execute(parameter);
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
