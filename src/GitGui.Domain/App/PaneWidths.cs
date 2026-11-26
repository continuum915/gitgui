namespace GitGui.Domain.App;

/// <summary>Pane widths in pixels the user left the splitters at: the sidebar, and the middle pane per mode.</summary>
public sealed record PaneWidths(double Sidebar, double Changes, double History)
{
    public static PaneWidths Default { get; } = new(230, 330, 520);

    /// <summary>The middle pane in Compare. Files saved before Compare existed load with the default.</summary>
    public double Compare { get; init; } = 360;

    /// <summary>The middle pane in the File tab (file history). Older files load with the default.</summary>
    public double File { get; init; } = 360;
}
