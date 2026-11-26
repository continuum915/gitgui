using GitGui.App.Controls;
using GitGui.App.Views;

namespace GitGui.UnitTests.Presentation;

/// <summary>When the toolbar takes a second row, and the window's opening width.</summary>
public sealed class ToolbarRowsTests
{
    // Widths measured from the sample repository: pickers, Fetch … Stash, Merge and Rebase, Refresh … palette.
    private const double Place = 480;
    private const double Sync = 335;
    private const double Branch = 164;
    private const double App = 254;

    [Fact]
    public void One_row_needs_the_groups_two_separators_and_the_gap()
    {
        var expected = Place + Sync + Branch + App + 2 * ToolbarRows.SeparatorSlot + ToolbarRows.MinimumGap;

        Assert.Equal(expected, ToolbarRows.OneRowWidth(Place, Sync, Branch, App));
    }

    [Fact]
    public void Exactly_enough_room_is_one_row_and_a_pixel_less_is_two()
    {
        var needed = ToolbarRows.OneRowWidth(Place, Sync, Branch, App);

        Assert.True(ToolbarRows.FitsOneRow(Place, Sync, Branch, App, needed));
        Assert.False(ToolbarRows.FitsOneRow(Place, Sync, Branch, App, needed - 1));
    }

    [Fact]
    public void The_choice_depends_only_on_the_width_so_it_cannot_flip_back_and_forth()
    {
        var needed = ToolbarRows.OneRowWidth(Place, Sync, Branch, App);

        for (var width = needed - 3; width <= needed + 3; width += 0.25)
        {
            Assert.Equal(width >= needed, ToolbarRows.FitsOneRow(Place, Sync, Branch, App, width));
        }
    }

    [Theory]
    [InlineData(1920, 1360)]
    [InlineData(1360, 1360)]
    [InlineData(1359, 1280)]
    [InlineData(1280, 1280)]
    [InlineData(1024, 1280)]
    public void The_window_opens_at_1360_when_the_screen_has_room(double workingArea, double expected)
    {
        Assert.Equal(expected, WindowSize.InitialWidth(workingArea));
    }

    // The diff header's buttons covered the side pill and counts in a narrow pane.
    [Theory]
    [InlineData(300, 380, 160, 552, true)]  // 380 + 12 + 160
    [InlineData(300, 380, 160, 551, false)]
    [InlineData(100, 380, 160, 492, true)]  // a short first child needs only its own width
    [InlineData(100, 380, 160, 491, false)]
    public void The_diff_header_buttons_stay_on_the_line_while_the_file_keeps_its_minimum(double info, double actions, double min, double available, bool oneLine)
    {
        Assert.Equal(oneLine, SpillRow.FitsOneLine(info, actions, min, available));
    }
}
