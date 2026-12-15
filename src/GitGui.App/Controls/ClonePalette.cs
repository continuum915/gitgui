using Avalonia.Data.Converters;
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

    private static readonly IBrush[] Tints = Brushes.Select(brush => (IBrush)new ImmutableSolidColorBrush(((ISolidColorBrush)brush).Color, 0.16)).ToArray();

    /// <summary>The brush for a clone's stable index; indexes beyond the palette wrap around.</summary>
    public static IBrush ForIndex(int index) => Brushes[Wrap(index)];

    /// <summary>Binds a clone's colour index to its brush.</summary>
    public static IValueConverter BrushConverter { get; } = new FuncValueConverter<int, IBrush>(ForIndex);

    /// <summary>Binds a clone's colour index to a faint tint of it (the repository rail's initials).</summary>
    public static IValueConverter TintConverter { get; } = new FuncValueConverter<int, IBrush>(index => Tints[Wrap(index)]);

    private static int Wrap(int index) => ((index % Brushes.Length) + Brushes.Length) % Brushes.Length;
}
