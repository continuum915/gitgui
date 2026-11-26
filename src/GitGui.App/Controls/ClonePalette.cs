using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace GitGui.App.Controls;

/// <summary>
/// Colours that identify a clone (and all of its worktrees). Kept apart from the accent so a clone
/// stripe never looks like a selection. Mirrors the CloneNBrush resources in Themes/Tokens.axaml.
/// </summary>
public static class ClonePalette
{
    private static readonly IBrush[] Brushes =
    [
        new ImmutableSolidColorBrush(Color.Parse("#A98BE8")),
        new ImmutableSolidColorBrush(Color.Parse("#E0895A")),
        new ImmutableSolidColorBrush(Color.Parse("#4FA9D6")),
        new ImmutableSolidColorBrush(Color.Parse("#D4B44A")),
        new ImmutableSolidColorBrush(Color.Parse("#D46F9C")),
        new ImmutableSolidColorBrush(Color.Parse("#7FB86A")),
    ];

    public static int Count => Brushes.Length;

    /// <summary>The brush for a clone's stable index; indexes beyond the palette wrap around.</summary>
    public static IBrush ForIndex(int index) => Brushes[((index % Brushes.Length) + Brushes.Length) % Brushes.Length];
}
