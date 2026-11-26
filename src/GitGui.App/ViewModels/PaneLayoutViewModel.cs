using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>A pane's allowed width range (design §15) and its default.</summary>
public readonly record struct PaneLimits(double Min, double Max, double Default)
{
    public double Clamp(double width) => double.IsFinite(width) ? Math.Clamp(width, Min, Max) : Default;
}

/// <summary>
/// Splitter positions: the sidebar width, and the middle pane's width per mode (Changes, History, Compare and File each have
/// their own). Widths are clamped to the design's limits, applied from the saved
/// preferences at startup, and saved when the user finishes dragging a splitter.
/// </summary>
public sealed class PaneLayoutViewModel : ViewModelBase
{
    public static readonly PaneLimits SidebarLimits = new(170, 340, 230);
    public static readonly PaneLimits ChangesLimits = new(240, 520, 330);
    public static readonly PaneLimits HistoryLimits = new(360, 720, 520);
    public static readonly PaneLimits CompareLimits = new(300, 560, 360);
    public static readonly PaneLimits FileLimits = new(300, 560, 360);

    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private PaneWidths _widths = PaneWidths.Default;

    public PaneLayoutViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _preferences = preferences;
        _state = state;
    }

    public double SidebarWidth => _widths.Sidebar;

    public double ChangesWidth => _widths.Changes;

    public double HistoryWidth => _widths.History;

    public double CompareWidth => _widths.Compare;

    /// <summary>The middle pane's width and limits for a mode.</summary>
    public (double Width, PaneLimits Limits) Middle(WorkspaceMode mode) => mode switch
    {
        WorkspaceMode.History => (_widths.History, HistoryLimits),
        WorkspaceMode.Compare => (_widths.Compare, CompareLimits),
        WorkspaceMode.File => (_widths.File, FileLimits),
        _ => (_widths.Changes, ChangesLimits)
    };

    /// <summary>Takes the saved widths at startup (clamped), without saving them again.</summary>
    public void Apply(PaneWidths saved) => _widths = Clamped(saved);

    /// <summary>Records where the user left the splitters and saves it. Returns the clamped widths now in effect.</summary>
    public PaneWidths Remember(double? sidebar, double middle, WorkspaceMode mode)
    {
        var next = mode switch
        {
            WorkspaceMode.History => _widths with { History = middle },
            WorkspaceMode.Compare => _widths with { Compare = middle },
            WorkspaceMode.File => _widths with { File = middle },
            _ => _widths with { Changes = middle }
        };
        next = Clamped(sidebar is { } width ? next with { Sidebar = width } : next);
        if (next != _widths)
        {
            _widths = next;
            _ = SaveAsync();
        }

        return _widths;
    }

    private static PaneWidths Clamped(PaneWidths widths) =>
        new(SidebarLimits.Clamp(widths.Sidebar), ChangesLimits.Clamp(widths.Changes), HistoryLimits.Clamp(widths.History))
        {
            Compare = CompareLimits.Clamp(widths.Compare),
            File = FileLimits.Clamp(widths.File)
        };

    // One save at a time, always of the latest widths.
    private async Task SaveAsync()
    {
        try
        {
            await _saving.WaitAsync();
            try
            {
                var saved = await _preferences.SetPaneWidthsAsync(_widths);
                if (saved.Warning is not null)
                {
                    _state.Show(OperationOutcome.Succeeded("Save layout", "Pane widths changed.").WithWarnings([saved.Warning]));
                }
            }
            finally
            {
                _saving.Release();
            }
        }
        catch (Exception exception)
        {
            _state.Report(exception);
        }
    }

    protected override void OnDisposed() => _saving.Dispose();
}
