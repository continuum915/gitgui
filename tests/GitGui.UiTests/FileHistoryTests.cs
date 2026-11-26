using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The File tab in the real window (rows, the commit's diff, keys, close, empty and error states), Dark and Light.</summary>
public sealed class FileHistoryTests
{
    public const string Path = "src/Ledger/Accounts/AccountService.cs";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    /// <summary>A realistic history for <see cref="Path"/>: a merge, the move into Accounts, edits and the add.</summary>
    internal static void ArrangeHistory(FakeFileHistory fake)
    {
        fake.Histories[Path] =
        [
            Named(FakeFileHistory.Revision(1, "Merge branch 'fix/rounding' into feature/transfer-limits", Path, parents: 2), "Sam Chen"),
            Named(FakeFileHistory.Revision(2, "Validate daily transfer limit per account", Path), "Mara Okafor"),
            Named(FakeFileHistory.Revision(6, "Move AccountService into Accounts", Path, GitFileState.Renamed, "src/Ledger/AccountService.cs"), "Priya Raman"),
            Named(FakeFileHistory.Revision(20, "Reject transfers from frozen accounts", "src/Ledger/AccountService.cs"), "Sam Chen"),
            Named(FakeFileHistory.Revision(45, "Add AccountService", "src/Ledger/AccountService.cs", GitFileState.Added), "Mara Okafor")
        ];
        fake.Uncommitted[Path] = new GitCommitFile(Path, null, GitFileState.Modified) { Added = 9, Deleted = 2 };
    }

    private static FileRevision Named(FileRevision revision, string author) =>
        revision with { Commit = revision.Commit with { AuthorName = author } };

    private static async Task<UiDriver> StartAsync(string path = Path)
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        ArrangeHistory(ui.Ui.H.FileHistory);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        ui.Ui.Workspace.File.OpenCommand.Execute(new FileHistoryRequest(path, FileHistoryStart.Head));
        await ui.UntilAsync(() => !ui.Ui.FileHistory.Reader.IsLoading && ui.Ui.FileHistory.Header.Count.Length > 0);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_file_tab_lists_the_uncommitted_row_a_merge_and_a_rename_and_shows_the_uncommitted_diff(string theme)
    {
        using var ui = await StartAsync();
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await ui.SettleAsync();

        Assert.Equal("File · AccountService.cs", ((TextBlock)ui.Find<Button>("Show file history").Content!).Text);
        Assert.True(ui.Find<Button>("Close file history").IsEffectivelyVisible);
        Assert.Equal(6, ui.Find<ListBox>("File revisions").ItemCount);
        Assert.Equal("UNCOMMITTED", ui.Ui.Diff.Header?.Side);
        Assert.True(ui.Find<Border>("Revision header").IsEffectivelyVisible);
        ui.Render("file-history-tab", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Arrow_keys_move_through_the_commits_and_the_main_pane_follows(string theme)
    {
        using var ui = await StartAsync();
        var list = ui.Find<ListBox>("File revisions");
        list.ContainerFromIndex(0)!.Focus();

        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Down);
        await ui.UntilAsync(() => ui.Ui.Diff.Header?.Side == FakeFileHistory.Id(6)[..7] && ui.Ui.Diff.Lines.Count > 0);
        await ui.SettleAsync();

        Assert.Equal("Move AccountService into Accounts", ui.Ui.FileHistory.SelectedRow?.Subject);
        Assert.Equal("src/Ledger/AccountService.cs → ", ui.Ui.Diff.Header?.RenamedFrom);
        ui.Render("file-history-commit-diff", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_file_without_commits_and_a_failed_read_say_so_in_the_pane(string theme)
    {
        using var ui = await StartAsync("src/Ledger/Accounts/NewPolicy.cs");

        Assert.Equal(FileHistoryText.NoCommits, ui.Find<TextBlock>("File history message").Text);
        Assert.True(ui.Find<StackPanel>("Select a revision").IsEffectivelyVisible);
        ui.Render("file-history-empty", Theme(theme));

        ui.Ui.H.FileHistory.Failure = new GitCommandException("Unable to read the file's history.", new GitCommandResult(128, string.Empty, "fatal: bad object"));
        ui.Ui.Workspace.File.OpenCommand.Execute(new FileHistoryRequest(Path, FileHistoryStart.Head));
        await ui.UntilAsync(() => ui.Ui.FileHistory.Message is not null && !ui.Ui.FileHistory.Reader.IsLoading);
        await ui.SettleAsync();

        Assert.Equal("Could not read the history: Unable to read the file's history.", ui.Find<TextBlock>("File history message").Text);
        ui.Render("file-history-error", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Close_returns_to_the_previous_tab_and_ctrl_4_shows_the_file_tab_again()
    {
        using var ui = await StartAsync();
        await ui.ClickAsync("Show history");
        Assert.True(ui.Ui.Workspace.IsHistory);

        await ui.PressAsync(Key.D4, RawInputModifiers.Control);
        Assert.True(ui.Ui.Workspace.IsFile);
        await ui.ClickAsync("Close file history");
        await ui.SettleAsync();

        Assert.Equal(WorkspaceMode.History, ui.Ui.Workspace.Modes.Mode);
        Assert.DoesNotContain(ui.FindAll<Button>("Show file history"), b => b.IsEffectivelyVisible);
    }
}
