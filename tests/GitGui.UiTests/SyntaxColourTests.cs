using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.Controls;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>Syntax colouring in diff lines, by file type, in both themes and both layouts.</summary>
public sealed class SyntaxColourTests
{
    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private const string Json = """
        @@ -1,6 +1,7 @@
         {
           "Logging": {
        -    "Level": "Information",
        +    "Level": "Debug",
        +    "Console": true,
             "Retain": null
           }
         }
        """;

    private const string Axaml = """
        @@ -4,4 +4,5 @@
         <!-- commit composer -->
        -<Button Classes="primary" Content="Commit" />
        +<Button Classes="primary"
        +        AutomationProperties.Name="Commit" Content="{Binding Commit.CommitLabel}" />
         </DockPanel>
        """;

    private static async Task<UiDriver> StartOnAsync(string path, string diff)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.Statuses[SampleRepository.Root] = SampleRepository.Status() with
            {
                Files = [new GitFileStatus(path, null, GitFileState.Unmodified, GitFileState.Modified, false)]
            };
            git.DiffContent = new GitDiffContent(GitDiffKind.Text, diff);
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Working.Count == 1);
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await ui.SettleAsync();
        return ui;
    }

    private static IEnumerable<Run> Runs(UiDriver ui) =>
        ui.Window.GetVisualDescendants().OfType<CodeText>().SelectMany(text => text.Inlines?.OfType<Run>() ?? []);

    private static IBrush? Token(string key, ThemeVariant theme) =>
        Avalonia.Application.Current!.TryGetResource(key, theme, out var value) ? value as IBrush : null;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Json_keys_values_and_keywords_take_the_theme_colours(string theme)
    {
        using var ui = await StartOnAsync("src/Ledger/appsettings.Development.json", Json);
        ui.Render("syntax-json", Theme(theme));

        var variant = Theme(theme);
        var key = Runs(ui).First(run => run.Text == "\"Logging\"");
        Assert.Equal(Token("SynTypeBrush", variant), key.Foreground);
        Assert.Equal(Token("SynStringBrush", variant), Runs(ui).First(run => run.Text == "\"Debug\"").Foreground);
        Assert.Equal(Token("SynKeywordBrush", variant), Runs(ui).First(run => run.Text == "null").Foreground);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Markup_colours_in_split_view_including_a_tag_continued_on_the_next_line(string theme)
    {
        using var ui = await StartOnAsync("src/GitGui.App/Views/ChangesPaneView.axaml", Axaml);
        ui.Ui.Diff.Layout.Apply(DiffLayout.Split);
        await ui.SettleAsync();
        ui.Render("syntax-axaml-split", Theme(theme));

        var comment = Runs(ui).First(run => run.Text == "<!-- commit composer -->");
        Assert.Equal(FontStyle.Italic, comment.FontStyle);
        Assert.Contains(Runs(ui), run => run.Text == "AutomationProperties.Name");
    }

    [AvaloniaFact]
    public async Task Unknown_file_types_stay_plain_text()
    {
        using var ui = await StartOnAsync("Makefile", "@@ -1 +1 @@\n-build: old\n+build: new\n");

        var code = ui.Window.GetVisualDescendants().OfType<CodeText>().Where(text => text.IsEffectivelyVisible).ToArray();
        Assert.NotEmpty(code);
        Assert.All(code, text => Assert.Null(text.Inlines));
        Assert.Contains(code, text => text.Text == "build: new");
    }
}
