using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>Rebase labels, the fallback panel, the edited-since callout, F8, row counts and the palette.</summary>
public sealed class ConflictFallbackTests
{
    private const string Text = "src/Ledger/Accounts/AccountService.cs";
    private const string Image = "docs/images/transfer-flow.png";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static GitFileStatus Conflicted(string path) =>
        new(path, null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true);

    private static GitRepositoryStatus Rebasing()
    {
        var status = SampleRepository.Status();
        return status with
        {
            Files = [Conflicted(Text), Conflicted(Image), .. status.Files.Skip(2)],
            HasConflicts = true,
            InProgressOperation = GitOperationKind.Rebase,
            Operation = new GitOperationProgress(GitOperationKind.Rebase)
            {
                Branch = SampleRepository.Branch, Onto = "main", Step = 2, Total = 3, CurrentCommitId = "9f3c2a1b7e", CurrentSubject = "Round transfer amounts"
            }
        };
    }

    private static async Task<UiDriver> StartAsync(ConflictFile text)
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        ui.Ui.H.ConflictFiles.Files[Text] = text;
        ui.Ui.H.ConflictFiles.Files[Image] = new ConflictFile(Image, ConflictFileKind.Binary, null, new ConflictWorkingFile("h", ConflictEncoding.Utf8, "\n", false));
        ui.Git.Statuses[SampleRepository.Root] = Rebasing();
        await ui.Ui.H.Sessions.RefreshAsync();
        await ui.UntilAsync(() => ui.Ui.Changes.ConflictCount == 2);
        return ui;
    }

    private static async Task<ConflictEditorViewModel> SelectAsync(UiDriver ui, string path)
    {
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Conflicts.Single(entry => entry.Path == path);
        var editor = (ConflictEditorViewModel)ui.Ui.Workspace.MainContent;
        await ui.UntilAsync(() => !editor.IsLoading);
        await ui.SettleAsync();
        return editor;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_rebase_conflict_names_onto_and_your_commit_and_rows_show_progress(string theme)
    {
        using var ui = await StartAsync(FakeConflicts.Text(Text, FakeConflicts.TwoRegions()));
        var editor = await SelectAsync(ui, Text);

        await ui.ClickAsync("Use upstream in conflict 1");
        await ui.SettleAsync();

        Assert.Equal("UPSTREAM", editor.Labels.OursKey);
        Assert.Equal("9f3c2a1 Round transfer amounts", editor.Labels.TheirsDetail);
        Assert.NotNull(ui.Find<Button>("Use your commit in conflict 2"));
        Assert.Equal("1/2", ui.Ui.Changes.Conflicts.Single(entry => entry.Path == Text).ConflictRow!.Progress);
        Assert.Equal("Resolve each conflict below, then Mark resolved.", ui.Find<TextBlock>("Operation hint").Text);
        ui.Render("conflict-editor-rebase", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_binary_conflict_offers_whole_sides(string theme)
    {
        using var ui = await StartAsync(FakeConflicts.Text(Text, FakeConflicts.TwoRegions()));
        var editor = await SelectAsync(ui, Image);

        Assert.True(editor.IsFallback);
        Assert.True(ui.Find<Button>("Use your commit for the whole file").IsEffectivelyEnabled);
        ui.Render("conflict-binary", Theme(theme));

        await ui.ClickAsync("Use upstream for the whole file");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        await ui.SettleAsync();
        Assert.Equal($"git checkout --ours -- {Image} && git add -- {Image}", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("conflict-binary-confirm", Theme(theme));
        await ui.ClickAsync("Cancel");
        Assert.Empty(ui.Ui.H.ConflictFiles.Sides);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task An_edited_file_warns_and_shows_the_users_version(string theme)
    {
        using var ui = await StartAsync(FakeConflicts.Text(Text, FakeConflicts.TwoRegions(), edited: true));
        var editor = await SelectAsync(ui, Text);

        Assert.True(ui.Find<Border>("Edited since the conflict").IsEffectivelyVisible);
        ui.Render("conflict-edited-since", Theme(theme));

        await ui.ClickAsync("Show my version");
        await ui.SettleAsync();
        Assert.True(editor.IsShowingMine);
        await ui.ClickAsync("Back to the editor");
        await ui.SettleAsync();
        Assert.True(editor.IsEditorShown);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task F8_goes_through_open_regions_and_on_to_the_next_conflicted_file()
    {
        using var ui = await StartAsync(FakeConflicts.Text(Text, FakeConflicts.TwoRegions()));
        var editor = await SelectAsync(ui, Text);
        var focused = new List<int>();
        editor.FocusRequested += (_, region) => focused.Add(region.Index);

        await ui.PressAsync(Key.F8);
        await ui.PressAsync(Key.F8);
        Assert.Equal([1, 2], focused);

        await ui.PressAsync(Key.F8);
        await ui.UntilAsync(() => ui.Ui.Changes.SelectedWorking?.Path == Image);

        await ui.PressAsync(Key.F8, RawInputModifiers.Shift);
        await ui.UntilAsync(() => ui.Ui.Changes.SelectedWorking?.Path == Text);
    }

    [AvaloniaFact]
    public async Task The_palette_offers_the_editors_commands()
    {
        using var ui = await StartAsync(FakeConflicts.Text(Text, FakeConflicts.TwoRegions()));
        await SelectAsync(ui, Text);

        ui.Ui.Palette.OpenCommand.Execute(null);
        ui.Ui.Palette.Filter = "in this file";
        await ui.SettleAsync();

        Assert.Contains(ui.Ui.Palette.Rows, row => row.Label == "Use upstream in every conflict in this file");
        Assert.Contains(ui.Ui.Palette.Rows, row => row.Label == "Use your commit in every conflict in this file");
    }
}
