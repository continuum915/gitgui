using Avalonia.VisualTree;
using Avalonia.Input;

namespace GitGui.App.Views;

/// <summary>
/// Key bindings are written with Ctrl. On macOS the platform's command key is Cmd (Avalonia's
/// <c>PlatformHotkeyConfiguration.CommandModifiers</c>), so the bindings are rewritten to it when a view attaches.
/// Other platforms keep Ctrl.
/// </summary>
public static class PlatformKeys
{
    /// <summary>Rewrites every Ctrl binding on <paramref name="element"/> for the window's platform.</summary>
    public static void Adapt(InputElement element)
    {
        var command = element.GetPlatformSettings()?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control;
        Adapt(element, command);
    }

    public static void Adapt(InputElement element, KeyModifiers command)
    {
        foreach (var binding in element.KeyBindings)
        {
            binding.Gesture = Map(binding.Gesture, command);
        }
    }

    /// <summary>Ctrl+B becomes Cmd+B when <paramref name="command"/> is Meta; anything without Ctrl is unchanged.</summary>
    public static KeyGesture Map(KeyGesture gesture, KeyModifiers command) =>
        command == KeyModifiers.Control || !gesture.KeyModifiers.HasFlag(KeyModifiers.Control)
            ? gesture
            : new KeyGesture(gesture.Key, (gesture.KeyModifiers & ~KeyModifiers.Control) | command);
}
