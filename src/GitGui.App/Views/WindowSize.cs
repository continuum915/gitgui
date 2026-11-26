namespace GitGui.App.Views;

/// <summary>The main window's opening size.</summary>
public static class WindowSize
{
    /// <summary>Wide enough for a one-row toolbar with typical names.</summary>
    public const double PreferredWidth = 1360;

    /// <summary>The width in MainWindow.axaml, used when the screen has no room for <see cref="PreferredWidth"/>.</summary>
    public const double FallbackWidth = 1280;

    /// <summary>The opening width for a screen whose working area is this wide, in device-independent pixels.</summary>
    public static double InitialWidth(double workingAreaWidth) =>
        workingAreaWidth >= PreferredWidth ? PreferredWidth : FallbackWidth;
}
