using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Row menus (mouse and keyboard), the group dialogs, and the palette's Repository groups section.</summary>
public sealed class RepositoryGroupEditTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static IReadOnlyList<RepositoryGroup> Saved(UiDriver ui) => ui.Git.SavedStates[^1].RepositoryGroups;

    private static async Task<ContextMenu> RightClickAsync(UiDriver ui, string row)
    {
        var button = ui.Find<Button>(row);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 4, button.Bounds.Height / 2), ui.Window)!.Value;
        ui.Window.MouseMove(point);
        ui.Window.MouseDown(point, MouseButton.Right);
        ui.Window.MouseUp(point, MouseButton.Right);
        await ui.SettleAsync();
        Assert.True(button.ContextMenu!.IsOpen);
        return button.ContextMenu;
    }

    private static MenuItem Item(ItemsControl parent, string name) =>
        parent.GetRealizedContainers().OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == name);

    // Opens the first entry's submenu (Add to / Move to group) and returns the entry named <paramref name="target"/> in it.
    private static async Task<MenuItem> SubmenuItemAsync(UiDriver ui, ContextMenu menu, string target)
    {
        var parent = (MenuItem)menu.GetRealizedContainers().First();
        parent.IsSubMenuOpen = true;
        await ui.SettleAsync();
        return Item(parent, target);
    }

    private static async Task RunAsync(UiDriver ui, MenuItem item)
    {
        item.Command!.Execute(item.CommandParameter);
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_recent_repository_is_added_to_a_new_group_from_its_row_menu(string theme)
    {
        using var ui = await RepositoryGroupsMenuTests.OpenMenuAsync(RepositoryGroupsMenuTests.Arrange);
        await ui.UntilAsync(() => ui.Ui.Picker.Lists.Recents.Count == 2);
        await ui.SettleAsync();

        var menu = await RightClickAsync(ui, "ledger-web");
        var create = await SubmenuItemAsync(ui, menu, "Add to a new group");
        Assert.Equal(["Add to Clients", "Add to Tools", "Add to a new group"],
            ((MenuItem)menu.GetRealizedContainers().First()).GetRealizedContainers().Select(AutomationProperties.GetName));
        ui.Render("repository-groups-row-menu", Theme(theme));

        await RunAsync(ui, create);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RepositoryGroupForm });
        await ui.SettleAsync();
        var box = ui.Find<TextBox>("Group name");
        await ui.TypeAsync(box, "clients");
        Assert.Equal("A group named Clients already exists", ui.Find<TextBlock>("Group name problem").Text);
        ui.Render("repository-groups-new-group-dialog", Theme(theme));

        box.SelectAll();
        await ui.TypeAsync(box, "Web");
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is null);

        Assert.Equal(["Clients", "Tools", "Web"], Saved(ui).Select(group => group.Name));
        Assert.Equal([@"C:\src\ledger-web"], Saved(ui)[2].Paths);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == "Added ledger-web to Web.");
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_member_moves_between_groups_and_is_removed_from_the_keyboard_menu()
    {
        using var ui = await RepositoryGroupsMenuTests.OpenMenuAsync(RepositoryGroupsMenuTests.Arrange);

        var menu = await RightClickAsync(ui, "Grouped payments");
        Assert.Equal(["Move to group", "Remove from group"], menu.GetRealizedContainers().Select(AutomationProperties.GetName));
        await RunAsync(ui, await SubmenuItemAsync(ui, menu, "Move to Tools"));
        menu.Close();
        await ui.UntilAsync(() => Saved(ui)[1].Paths.Contains(RepositoryGroupsMenuTests.Payments));
        Assert.DoesNotContain(RepositoryGroupsMenuTests.Payments, Saved(ui)[0].Paths);

        // The menu stays open after a move, so the result is in view. Keyboard: Shift+F10 on a focused member row opens the same menu.
        Assert.True(ui.Ui.Picker.IsOpen);
        await ui.SettleAsync();
        var row = ui.Find<Button>("Grouped ledger-service");
        row.Focus();
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);
        Assert.True(row.ContextMenu!.IsOpen);
        await RunAsync(ui, Item(row.ContextMenu, "Remove from group"));
        row.ContextMenu.Close();

        Assert.Null(ui.Ui.Overlay.Dialog); // no confirmation: nothing on disk changes
        await ui.UntilAsync(() => !Saved(ui)[0].Paths.Contains(RepositoryGroupsMenuTests.Clone));
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_group_is_renamed_and_deleted_from_its_header(string theme)
    {
        using var ui = await RepositoryGroupsMenuTests.OpenMenuAsync(RepositoryGroupsMenuTests.Arrange);

        await ui.HoverAsync(ui.Find<Button>("Group Clients"));
        await ui.ClickAsync("Rename group Clients");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RepositoryGroupForm });
        await ui.SettleAsync();
        var box = ui.Find<TextBox>("Group name");
        Assert.Equal("Clients", box.Text);
        Assert.False(ui.Find<Button>("Rename").IsEffectivelyEnabled);
        ui.Render("repository-groups-rename-dialog", Theme(theme));
        box.SelectAll();
        await ui.TypeAsync(box, "Customers");
        await ui.ClickAsync("Rename");
        await ui.UntilAsync(() => Saved(ui)[0].Name == "Customers");

        await ui.ClickAsync("Repository");
        await ui.UntilAsync(() => ui.Ui.Picker.IsOpen);
        await ui.SettleAsync();
        await ui.HoverAsync(ui.Find<Button>("Group Customers"));
        await ui.ClickAsync("Delete group Customers");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        await ui.SettleAsync();
        Assert.Equal("Delete group Customers?", ui.Ui.Overlay.Dialog!.Title);
        Assert.Equal("Its 3 repositories are not changed on disk.", ui.Ui.Overlay.Dialog.Subtitle);
        ui.Render("repository-groups-delete-dialog", Theme(theme));
        await ui.ClickAsync("Delete group");
        await ui.UntilAsync(() => Saved(ui).Count == 1);

        Assert.Equal("Tools", Saved(ui)[0].Name);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_open_repository_is_added_through_the_group_dropdown(string theme)
    {
        using var ui = await RepositoryGroupsMenuTests.OpenMenuAsync(git =>
        {
            RepositoryGroupsMenuTests.Arrange(git);
            git.State = git.State with { RepositoryGroups = [new("Clients", [RepositoryGroupsMenuTests.Payments]), new("Tools", [])] };
        });

        Assert.Equal("Add ledger-service to group…", ui.Ui.Groups.Edit.AddOpenLabel);
        await ui.ClickAsync("Add this repository to a group");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RepositoryGroupForm });
        await ui.SettleAsync();

        Assert.False(ui.Ui.Picker.IsOpen);
        Assert.Equal("Add ledger-service to a group", ui.Ui.Overlay.Dialog!.Title);
        Assert.Equal("Clients", ui.Find<ComboBox>("Group").SelectedItem);
        Assert.Empty(ui.FindAll<TextBox>("Group name"));
        ui.Render("repository-groups-add-open-dialog", Theme(theme));

        ui.Find<ComboBox>("Group").SelectedItem = RepositoryGroupForm.NewGroupChoice;
        await ui.SettleAsync();
        await ui.TypeAsync(ui.Find<TextBox>("Group name"), "Ledger");
        var form = (RepositoryGroupForm)ui.Ui.Overlay.Dialog!.Body!;
        Assert.Equal((RepositoryGroupForm.NewGroupChoice, "Ledger", true), (form.Choice, form.Name, form.CanSave));
        await ui.ClickAsync("Add");
        Assert.Null(ui.Ui.Overlay.Dialog);
        await ui.UntilAsync(() => Saved(ui).Count == 3);

        Assert.Equal([RepositoryGroupsMenuTests.Clone], Saved(ui)[1].Paths);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_palette_lists_a_groups_members_when_its_name_is_typed(string theme)
    {
        using var ui = await RepositoryGroupsMenuTests.OpenMenuAsync(RepositoryGroupsMenuTests.Arrange);
        ui.Ui.Picker.IsOpen = false;
        await ui.SettleAsync();

        await ui.PressAsync(Key.K, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.Palette.IsOpen);
        ui.Ui.Palette.Filter = "clients";
        await ui.SettleAsync();

        var rows = ui.Ui.Palette.Rows.Where(row => row.Item.Section == "Repository groups").ToArray();
        Assert.Equal(["billing-api", "ledger-service", "payments"], rows.Select(row => row.Label));
        Assert.False(rows[0].IsEnabled);
        Assert.Equal("Folder not found", rows[0].Tooltip);
        ui.Render("repository-groups-palette", Theme(theme));
        BindingErrors.AssertNone();
    }
}
