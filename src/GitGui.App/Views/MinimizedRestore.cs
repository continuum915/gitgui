using Avalonia.Controls;

namespace GitGui.App.Views;

/// <summary>
/// With the title bar drawn by the app (ExtendClientAreaToDecorationsHint), Windows activates a minimized window from its
/// taskbar button without restoring it, so it is restored on activation, to the state it had before it was minimized
/// (normal or maximized). Attach before anything else handles <see cref="WindowBase.Activated"/>.
/// </summary>
internal static class MinimizedRestore
{
    public static void Attach(Window window)
    {
        var before = WindowState.Normal;
        window.PropertyChanged += (_, change) =>
        {
            if (change.Property == Window.WindowStateProperty && change is { NewValue: WindowState.Minimized, OldValue: WindowState previous })
            {
                before = previous;
            }
        };
        window.Activated += (_, _) =>
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = before;
            }
        };
    }
}
