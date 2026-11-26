using System.Windows.Input;

namespace GitGui.App.Commands;

/// <summary>
/// ICommand over an async delegate. Owns availability, ignores re-entry while running, and is the final
/// UI error boundary: nothing thrown by the delegate can escape to the dispatcher.
/// </summary>
public sealed class AsyncActionCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private readonly Action<Exception> _onError;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private bool _isRunning;

    public AsyncActionCommand(Func<object?, Task> execute, Action<Exception> onError, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _onError = onError;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_isRunning && (_canExecute?.Invoke(parameter) ?? true);

    public async void Execute(object? parameter) => await ExecuteAsync(parameter);

    public async Task ExecuteAsync(object? parameter)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _isRunning = true;
        RaiseCanExecuteChanged();

        try
        {
            await _execute(parameter);
        }
        catch (OperationCanceledException)
        {
            // Cancellation is an outcome handled by the workflow, not an error.
        }
        catch (Exception exception)
        {
            _onError(exception);
        }
        finally
        {
            _isRunning = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged()
    {
        if (_context is null || SynchronizationContext.Current == _context)
        {
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _context.Post(_ => CanExecuteChanged?.Invoke(this, EventArgs.Empty), null);
    }
}
