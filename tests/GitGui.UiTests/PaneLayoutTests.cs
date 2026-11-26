using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.Domain.App;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Splitters, pane limits and remembered widths.</summary>
public sealed class PaneLayoutTests
{
    private static async Task<UiDriver> StartAsync(Action<GitGui.UnitTests.Support.FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        await ui.SettleAsync();
        return ui;
    }

    private static Grid Panes(UiDriver ui) => ui.Window.FindControl<Grid>("Panes")!;

    // Drags a splitter sideways by dx pixels, as a user would.
    private static async Task DragAsync(UiDriver ui, string splitter, double dx)
    {
        var control = ui.Find<GridSplitter>(splitter);
        var start = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), ui.Window)!.Value;
        ui.Window.MouseDown(start, MouseButton.Left);
        ui.Window.MouseMove(start + new Point(dx / 2, 0), RawInputModifiers.LeftMouseButton);
        ui.Window.MouseMove(start + new Point(dx, 0), RawInputModifiers.LeftMouseButton);
        ui.Window.MouseUp(start + new Point(dx, 0), MouseButton.Left);
        await ui.SettleAsync();
    }

    [AvaloniaFact]
    public async Task Dragging_the_list_splitter_resizes_the_middle_pane_and_remembers_it_per_mode()
    {
        using var ui = await StartAsync();
        var middle = Panes(ui).ColumnDefinitions[2];
        Assert.Equal(330, middle.Width.Value);

        await DragAsync(ui, "Resize list", 60);
        await ui.UntilAsync(() => ui.Git.SavedStates.Count > 0 && ui.Git.SavedStates[^1].PaneWidths is not null);

        Assert.InRange(middle.Width.Value, 385, 395);
        Assert.InRange(ui.Git.SavedStates[^1].PaneWidths!.Changes, 385, 395);

        await ui.ClickAsync("Show history");
        Assert.Equal(520, middle.Width.Value);
        await ui.ClickAsync("Show changes");
        Assert.InRange(middle.Width.Value, 385, 395);
    }

    [AvaloniaFact]
    public async Task Widths_stay_within_the_design_limits()
    {
        using var ui = await StartAsync();

        await DragAsync(ui, "Resize sidebar", 400);
        await DragAsync(ui, "Resize list", -400);

        Assert.Equal(340, Panes(ui).ColumnDefinitions[0].Width.Value); // sidebar max
        Assert.Equal(240, Panes(ui).ColumnDefinitions[2].Width.Value); // Changes min
    }

    [AvaloniaFact]
    public async Task Saved_widths_are_applied_at_startup_and_a_hidden_sidebar_takes_no_room()
    {
        using var ui = await StartAsync(git => git.State = git.State with { PaneWidths = new PaneWidths(300, 400, 600) });
        var columns = Panes(ui).ColumnDefinitions;
        Assert.Equal((300d, 400d), (columns[0].Width.Value, columns[2].Width.Value));

        await ui.PressAsync(Key.B, RawInputModifiers.Control);
        Assert.Equal((0d, 0d), (columns[0].Width.Value, columns[1].Width.Value));

        await ui.PressAsync(Key.B, RawInputModifiers.Control);
        Assert.Equal(300, columns[0].Width.Value);
        ui.Render("pane-widths", ThemeVariant.Dark);
    }
}
