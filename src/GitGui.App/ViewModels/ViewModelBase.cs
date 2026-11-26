using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GitGui.App.ViewModels;

/// <summary>Change notification marshalled to the creating (UI) context, silent after disposal.</summary>
public abstract class ViewModelBase : INotifyPropertyChanged, IDisposable
{
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool IsDisposed { get; private set; }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        OnDisposed();
    }

    protected virtual void OnDisposed()
    {
    }

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(propertyName);
        return true;
    }

    /// <summary>Runs on the UI context captured at construction; inline when already there or none exists.</summary>
    protected void RunOnUiContext(Action action)
    {
        if (IsDisposed)
        {
            return;
        }

        if (_context is null || SynchronizationContext.Current == _context)
        {
            action();
            return;
        }

        _context.Post(_ =>
        {
            if (!IsDisposed)
            {
                action();
            }
        }, null);
    }

    protected void Raise([CallerMemberName] string? propertyName = null)
    {
        if (IsDisposed)
        {
            return;
        }

        if (_context is null || SynchronizationContext.Current == _context)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            return;
        }

        _context.Post(_ =>
        {
            if (!IsDisposed)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }, null);
    }
}
