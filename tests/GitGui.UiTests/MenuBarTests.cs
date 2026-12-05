using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The menu bar in the title bar, and the Help dialogs.</summary>
public sealed class MenuBarTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_menu_bar_sits_in_the_title_bar_and_takes_clicks(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);

        var bar = ui.Find<Border>("Title bar");
        var menu = ui.Find<Menu>("Menu bar");
        Assert.Equal(WindowDecorationsElementRole.User, WindowDecorationProperties.GetElementRole(menu)); // clickable inside the drag area
        Assert.Equal(WindowDecorationsElementRole.TitleBar, WindowDecorationProperties.GetElementRole(bar));
        var top = menu.TranslatePoint(default, bar)!.Value;
        Assert.True(top.Y >= 0 && top.Y + menu.Bounds.Height <= bar.Bounds.Height, "The menu fits inside the 34 px title bar.");
        Assert.Equal(["File", "Edit", "View", "Repository", "Help"], menu.Items.OfType<MenuEntry>().Select(entry => entry.Name));

        await ui.ClickAsync(ui.Find<MenuItem>("File menu"));
        await ui.UntilAsync(() => ui.FindAll<MenuItem>("Open in Terminal").Any());
        ui.Render("menu-bar-file", Theme(theme));

        var terminal = ui.Find<MenuItem>("Open in Terminal");
        Assert.True(terminal.IsEffectivelyEnabled);
        Assert.Equal(KeyGesture.Parse("Ctrl+Shift+T"), terminal.InputGesture);
        terminal.Command!.Execute(terminal.CommandParameter);
        await ui.SettleAsync();

        Assert.Equal([SampleRepository.Root], ui.Ui.H.Terminal.Opened);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task The_repository_menu_has_the_branch_submenu_and_reads_labels_on_open()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);

        await ui.ClickAsync(ui.Find<MenuItem>("Repository menu"));
        await ui.UntilAsync(() => ui.FindAll<MenuItem>("Branch").Any());

        var branch = ui.Find<MenuItem>("Branch");
        var names = branch.Items.OfType<MenuEntry>().Where(entry => !entry.IsSeparator).Select(entry => entry.Name).ToList();
        Assert.Contains($"Rename {SampleRepository.Branch}…", names);
        Assert.Contains($"Merge into {SampleRepository.Branch}…", names);
        Assert.Contains("Edit branch commits…", names);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Menus_still_open_after_a_dialog_has_been_shown()
    {
        // Regression: opening a dialog closed every popup by setting IsOpen locally, which cut each menu item's submenu
        // popup off its binding; after Add worktree (or any dialog) the menus never opened again.
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        await ui.PressAsync(Key.F1);
        Assert.NotNull(ui.Ui.Overlay.Dialog);
        ui.Ui.Overlay.Dialog!.Close(null);
        await ui.SettleAsync();

        await ui.ClickAsync(ui.Find<MenuItem>("File menu"));

        await ui.UntilAsync(() => ui.FindAll<MenuItem>("Open in Terminal").Any());
    }

    [AvaloniaFact]
    public async Task A_dialog_opening_closes_an_open_menu()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        var file = ui.Find<MenuItem>("File menu");
        await ui.ClickAsync(file);
        await ui.UntilAsync(() => ui.FindAll<MenuItem>("Open in Terminal").Any());

        ui.Ui.Shell.Help.ShowAboutCommand.Execute(null);
        await ui.SettleAsync();

        Assert.False(file.IsSubMenuOpen);
        Assert.Empty(ui.FindAll<MenuItem>("Open in Terminal"));
    }

    [AvaloniaFact]
    public async Task Edit_select_all_acts_on_the_text_box_that_had_focus()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);
        var summary = ui.Find<TextBox>("Commit summary");
        await ui.TypeAsync(summary, "Fix the parser");
        summary.SelectionStart = summary.SelectionEnd = 0;

        await ui.ClickAsync(ui.Find<MenuItem>("Edit menu"));
        await ui.UntilAsync(() => ui.FindAll<MenuItem>("Select all").Any());
        var selectAll = ui.Find<MenuItem>("Select all");
        Assert.True(selectAll.IsEffectivelyEnabled);
        Assert.False(ui.Find<MenuItem>("Undo").IsEffectivelyEnabled && !summary.CanUndo);
        selectAll.Command!.Execute(selectAll.CommandParameter);
        await ui.SettleAsync();

        Assert.Equal(0, summary.SelectionStart);
        Assert.Equal("Fix the parser".Length, summary.SelectionEnd);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task F1_shows_the_keyboard_shortcuts_and_lists_every_window_shortcut(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);

        await ui.PressAsync(Key.F1);

        Assert.Equal("Keyboard shortcuts", ui.Ui.Overlay.Dialog?.Title);
        Assert.True(ui.Find<ScrollViewer>("Keyboard shortcuts list").IsEffectivelyVisible);
        ui.Render("keyboard-shortcuts", Theme(theme));

        var listed = HelpViewModel.Shortcuts.SelectMany(group => group.Rows).Select(row => row.Keys).ToHashSet();
        foreach (var binding in ui.Window.KeyBindings)
        {
            Assert.Contains(Display(binding.Gesture), listed);
        }

        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task About_names_the_version_and_the_git_in_use(string theme)
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Bar.HasRepository);

        ui.Ui.Shell.Help.ShowAboutCommand.Execute(null);
        await ui.SettleAsync();

        Assert.Equal($"About {HelpViewModel.AppName}", ui.Ui.Overlay.Dialog?.Title);
        Assert.NotEqual("Shown once a repository is open", ui.Find<SelectableTextBlock>("About Git").Text);
        ui.Render("about", Theme(theme));
        BindingErrors.AssertNone();
    }

    // "Ctrl+D1" is shown as "Ctrl+1"; Escape as "Esc".
    private static string Display(KeyGesture gesture)
    {
        var key = gesture.Key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(gesture.Key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Key.Escape => "Esc",
            Key.OemComma => ",",
            _ => gesture.Key.ToString()
        };
        var modifiers = new List<string>();
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            modifiers.Add("Ctrl");
        }

        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            modifiers.Add("Shift");
        }

        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            modifiers.Add("Alt");
        }

        modifiers.Add(key);
        return string.Join("+", modifiers);
    }
}
