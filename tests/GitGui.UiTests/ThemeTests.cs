using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using GitGui.App.Controls;
using GitGui.Domain.App;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

public sealed class ThemeTests
{
    [AvaloniaFact]
    public async Task The_saved_theme_is_applied_when_the_window_opens()
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.State = git.State with { Settings = new AppSettings { Theme = ThemePreference.Dark } };
        });
        await ui.UntilAsync(() => Avalonia.Application.Current!.RequestedThemeVariant == ThemeVariant.Dark);

        await ui.ClickAsync("Settings");
        Assert.Equal(ThemePreference.Dark, ui.Ui.Theme.Preference);
        Assert.Equal(ThemePreference.Dark, Assert.IsType<ThemePreference>(ui.Find<ComboBox>("Theme").SelectedItem));
        Assert.DoesNotContain(ui.Git.SavedStates, state => state.Settings!.Theme != ThemePreference.Dark);
    }

    [AvaloniaFact]
    public async Task Choosing_a_theme_in_the_window_applies_and_saves_it()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);

        await ui.ClickAsync("Settings");
        ui.Find<ComboBox>("Theme").SelectedItem = ThemePreference.Light;
        await ui.UntilAsync(() => ui.Git.SavedStates.Any(state => state.Settings!.Theme == ThemePreference.Light));

        Assert.Equal(ThemeVariant.Light, Avalonia.Application.Current!.RequestedThemeVariant);
        var saved = ui.Git.SavedStates.Last();
        Assert.Equal(SampleRepository.Root, saved.CurrentRepositoryPath);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Style_gallery_renders_every_ported_style(string theme)
    {
        BindingErrors.Clear();
        var placeholder = new Button { Classes = { "tbtn", "placeholder" }, Content = "Stash" };
        ToolTip.SetTip(placeholder, "Not yet available: stashes");
        var window = new Window { Width = 900, Height = 560, Content = Gallery(placeholder) };
        window.Show();

        UiDriver.RenderWindow(window, "style-gallery", theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light);

        Assert.False(placeholder.IsEffectivelyEnabled);
        Assert.True(ToolTip.GetShowOnDisabled(placeholder));
        Assert.Equal("Inter", window.FontFamily.FamilyNames[0]);
        BindingErrors.AssertNone();
        window.Close();
    }

    private static Control Gallery(Button placeholder)
    {
        static StackPanel Row(params Control[] children)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 10) };
            row.Children.AddRange(children);
            return row;
        }

        static TextBlock Text(string text, params string[] classes)
        {
            var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            block.Classes.AddRange(classes);
            return block;
        }

        static Border Pill(string text, string kind) => new() { Classes = { "pill", kind }, Child = new TextBlock { Text = text } };

        static Control Swatch(string key) => new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(3),
            [!Border.BackgroundProperty] = new DynamicResourceExtension(key)
        };

        var icons = typeof(Icons).GetProperties().Select(p => (Control)new GlyphIcon { Data = (Geometry)p.GetValue(null)! }).ToArray();
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.AddRange(
        [
            Row(new Button { Classes = { "tbtn" }, Content = "Fetch" }, placeholder, new Button { Classes = { "sbtn" }, Content = "Stage file" },
                new Button { Classes = { "hbtn" }, Content = "Stage hunk" }, new Button { Classes = { "primary" }, Content = "Commit 3 files" },
                new Button { Classes = { "danger" }, Content = "Force push with lease" }, new Button { Classes = { "tab", "on" }, Content = "Changes" },
                new Button { Classes = { "tab" }, Content = "History" }),
            Row(Pill("feature/transfer-limits", "local"), Pill("origin/main", "remote"), Pill("◆ v2.4.0", "tag"), Pill("STAGED", "side"),
                Text("M", "st", "M"), Text("A", "st", "A"), Text("D", "st", "D"), Text("R", "st", "R"), Text("+16", "plus"), Text("−7", "minus"),
                Text("dim text", "dim"), Text("faint text", "faint"), Text("3f2a91c", "mono")),
            Row(icons),
            Row(Swatch("Clone0Brush"), Swatch("Clone1Brush"), Swatch("Clone2Brush"), Swatch("Clone3Brush"), Swatch("Clone4Brush"), Swatch("Clone5Brush"),
                Swatch("AccentBrush"), Swatch("AddBrush"), Swatch("DelBrush"), Swatch("ModBrush"), Swatch("RenBrush"),
                Swatch("SynKeywordBrush"), Swatch("SynTypeBrush"), Swatch("SynStringBrush")),
            new Button { Classes = { "row", "sel" }, Content = Text("Selected list row") },
            new Button { Classes = { "row" }, Content = Text("List row") },
            new Border { Classes = { "hunk" }, Child = Text("@@ -38,9 +38,17 @@", "hdr") },
            DiffLine("del", "-", "var source = await _accounts.GetAsync(request.SourceId, ct);"),
            DiffLine("add", "+", "var limit = await _limits.EvaluateAsync(source, request.Amount, ct);"),
            new TextBox { Classes = { "inp" }, PlaceholderText = "Summary (required)", Margin = new Thickness(0, 10, 0, 0), Width = 320, HorizontalAlignment = HorizontalAlignment.Left },
        ]);
        return new Border { [!Border.BackgroundProperty] = new DynamicResourceExtension("Surface1Brush"), Child = panel };
    }

    private static Grid DiffLine(string kind, string sign, string code)
    {
        var grid = new Grid { Classes = { "dl", kind }, ColumnDefinitions = new ColumnDefinitions("44,20,*") };
        grid.Children.Add(new TextBlock { Classes = { "ln" }, Text = "40" });
        grid.Children.Add(new TextBlock { Classes = { "sg" }, Text = sign, [Grid.ColumnProperty] = 1 });
        grid.Children.Add(new TextBlock { Classes = { "code" }, Text = code, [Grid.ColumnProperty] = 2 });
        return grid;
    }
}
