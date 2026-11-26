using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The sidebar branch-row menu (right-click, Shift+F10) and the rename dialog.</summary>
public sealed class BranchRenameTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 4);
        await ui.SettleAsync();
        return ui;
    }

    private static List<string?> Headers(ContextMenu menu) =>
        menu.Items.OfType<Control>().Where(item => item.IsVisible).Select(item => item is MenuItem menuItem ? menuItem.Header?.ToString() : "—").ToList();

    private static async Task<ContextMenu> OpenFromKeyboardAsync(UiDriver ui, string branch)
    {
        var row = ui.Find<Button>($"Branch {branch}");
        row.Focus();
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);
        Assert.True(row.ContextMenu!.IsOpen);
        return row.ContextMenu;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_branch_row_menu_opens_on_right_click_and_from_the_keyboard(string theme)
    {
        using var ui = await StartAsync();

        // Right-click, as a mouse user would; the menu opens at the pointer.
        var row = ui.Find<Button>("Branch spike/audit-trail");
        var point = row.TranslatePoint(new Point(row.Bounds.Width / 3, row.Bounds.Height / 2), ui.Window)!.Value;
        ui.Window.MouseMove(point);
        ui.Window.MouseDown(point, MouseButton.Right);
        ui.Window.MouseUp(point, MouseButton.Right);
        await ui.SettleAsync();
        var menu = row.ContextMenu!;
        Assert.True(menu.IsOpen);
        Assert.Equal(["Rename…", "Set upstream…", "—", "Delete…"], Headers(menu));
        Assert.True(ui.Find<MenuItem>("Set upstream").IsEffectivelyEnabled);
        Assert.True(ui.Find<MenuItem>("Rename branch").IsEffectivelyEnabled);
        Assert.True(ui.Find<MenuItem>("Delete branch").IsEffectivelyEnabled);
        ui.Render("branch-row-menu", Theme(theme));
        menu.Close();
        await ui.SettleAsync();

        // Shift+F10 on the current branch: Delete… is dimmed with its reason.
        menu = await OpenFromKeyboardAsync(ui, SampleRepository.Branch);
        var delete = ui.Find<MenuItem>("Delete branch");
        Assert.False(delete.IsEffectivelyEnabled);
        Assert.Equal("This is the branch you are on. Switch to another branch before deleting it.", ToolTip.GetTip(delete));
        Assert.True(ui.Find<MenuItem>("Rename branch").IsEffectivelyEnabled);
        ToolTip.SetPlacement(delete, PlacementMode.Right);
        ToolTip.SetIsOpen(delete, true);
        await ui.SettleAsync();
        ui.Render("branch-row-menu-keyboard", Theme(theme));
        ToolTip.SetIsOpen(delete, false);
        menu.Close();
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Renaming_from_the_row_menu_shows_the_callouts_checks_the_name_and_toasts(string theme)
    {
        using var ui = await StartAsync();

        await OpenFromKeyboardAsync(ui, "main");
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: BranchRenameForm });
        await ui.SettleAsync();

        var dialog = ui.Ui.Overlay.Dialog!;
        var box = ui.Find<TextBox>("New branch name");
        Assert.Equal("Rename branch main", dialog.Title);
        Assert.Equal("main", box.Text);
        Assert.Equal("main", box.SelectedText);
        Assert.Equal(2, dialog.Callouts.Count); // tracks origin/main; checked out in C:\src\ledger-service
        Assert.False(ui.Find<Button>("Rename").IsEffectivelyEnabled);
        ui.Render("branch-rename-dialog", Theme(theme));

        await ui.TypeAsync(box, "main..next");
        Assert.Equal("'main..next' is not a valid branch name. Avoid spaces, '~', '^', ':', '?', '*', '[', '..', a leading '-', and a trailing '.' or '.lock'.", ui.Find<TextBlock>("Rename problem").Text);
        Assert.False(ui.Find<Button>("Rename").IsEffectivelyEnabled);
        ui.Render("branch-rename-invalid", Theme(theme));

        box.SelectAll();
        await ui.TypeAsync(box, "trunk");
        Assert.Equal("git branch -m -- main trunk", dialog.Command);
        Assert.True(ui.Find<Button>("Rename").IsEffectivelyEnabled);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == "Renamed main to trunk");
        await ui.UntilAsync(() => ui.FindAll<Button>("Branch trunk").Any());
        await ui.SettleAsync();

        Assert.Equal([("main", "trunk", false)], ui.Git.RenameCalls);
        Assert.Null(ui.Ui.Overlay.Dialog);
        ui.Render("branch-rename-toast", Theme(theme));
        BindingErrors.AssertNone();
    }
}
