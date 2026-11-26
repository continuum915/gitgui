using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Pane limits, per-mode middle width, and saving the splitter positions.</summary>
public sealed class PaneLayoutTests
{
    private readonly Ui _ui = new();

    private PaneLayoutViewModel Panes => _ui.Workspace.Panes;

    [Fact]
    public void Defaults_and_limits_follow_the_design()
    {
        Assert.Equal((230d, 330d, 520d), (Panes.SidebarWidth, Panes.ChangesWidth, Panes.HistoryWidth));
        Assert.Equal((170d, 340d), (PaneLayoutViewModel.SidebarLimits.Min, PaneLayoutViewModel.SidebarLimits.Max));
        Assert.Equal((240d, 520d), (PaneLayoutViewModel.ChangesLimits.Min, PaneLayoutViewModel.ChangesLimits.Max));
        Assert.Equal((360d, 720d), (PaneLayoutViewModel.HistoryLimits.Min, PaneLayoutViewModel.HistoryLimits.Max));
        Assert.Equal((300d, 560d, 360d), (PaneLayoutViewModel.CompareLimits.Min, PaneLayoutViewModel.CompareLimits.Max, PaneLayoutViewModel.CompareLimits.Default));
    }

    [Fact]
    public async Task Remembering_updates_only_the_current_mode_clamps_and_saves()
    {
        var widths = Panes.Remember(sidebar: 999, middle: 400, WorkspaceMode.Changes);

        Assert.Equal(new PaneWidths(340, 400, 520), widths);
        Assert.Equal((400d, PaneLayoutViewModel.ChangesLimits), Panes.Middle(WorkspaceMode.Changes));
        Assert.Equal(520, Panes.Middle(WorkspaceMode.History).Width);
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count == 1);
        Assert.Equal(new PaneWidths(340, 400, 520), _ui.H.Git.SavedStates[0].PaneWidths);

        Panes.Remember(sidebar: null, middle: 100, WorkspaceMode.History); // hidden sidebar: its width is kept
        Assert.Equal(new PaneWidths(340, 400, 360), new PaneWidths(Panes.SidebarWidth, Panes.ChangesWidth, Panes.HistoryWidth));
    }

    [Fact]
    public void Saved_widths_are_applied_clamped_without_saving_and_an_unchanged_drag_saves_nothing()
    {
        Panes.Apply(new PaneWidths(10, double.NaN, 5000));

        Assert.Equal((170d, 330d, 720d), (Panes.SidebarWidth, Panes.ChangesWidth, Panes.HistoryWidth));
        Panes.Remember(170, 330, WorkspaceMode.Changes);
        Assert.Empty(_ui.H.Git.SavedStates);
    }

    [Fact]
    public async Task The_store_round_trips_widths_and_old_files_get_the_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gitgui-tests-{Guid.NewGuid():N}", "state.json");
        var store = new JsonAppStateStore(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, """{ "recentRepositoryPaths": [] }""");
        Assert.Null((await store.LoadAsync()).PaneWidths);

        await store.SaveAsync(new AppState(null, []) { PaneWidths = new PaneWidths(250, 300, 600) });

        Assert.Equal(new PaneWidths(250, 300, 600), (await store.LoadAsync()).PaneWidths);
        _ui.H.Git.State = new AppState(null, []);
        Assert.Equal(PaneWidths.Default, (await _ui.H.Preferences.LoadAsync()).PaneWidths);
    }
}
