using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The Changes pane (Conflicts / Staged / Changes rows) and the commit composer.</summary>
public sealed class ChangesPaneTests
{
    private const string Settings = "src/Ledger/appsettings.Development.json";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync(Action<FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(arrange ?? SampleRepository.Arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count + ui.Ui.Changes.Working.Count + ui.Ui.Changes.Conflicts.Count > 0 || ui.Ui.Changes.IsClean);
        return ui;
    }

    private static void WithFiles(FakeGit git, params GitFileStatus[] files)
    {
        SampleRepository.Arrange(git);
        git.Statuses[SampleRepository.Root] = SampleRepository.Status() with { Files = files, HasConflicts = files.Any(file => file.IsUnmerged) };
    }

    private static ListBoxItem RowOf(UiDriver ui, string list, string path) =>
        ui.Find<ListBox>(list).GetVisualDescendants().OfType<ListBoxItem>()
            .Single(item => item.DataContext is App.ViewModels.ChangeEntryViewModel entry && entry.Path == path);

    private static string? VisibleNote(UiDriver ui) =>
        ui.Window.GetVisualDescendants().OfType<App.Views.ChangesPaneView>().Single().GetVisualDescendants()
            .OfType<TextBlock>().Single(text => text.Classes.Contains("note-row") && text.IsEffectivelyVisible).Text;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Staged_and_unstaged_rows_show_letters_names_folders_and_the_partial_marker(string theme)
    {
        using var ui = await StartAsync();
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.TypeAsync(ui.Find<TextBox>("Commit summary"), "Validate daily transfer limit per account");

        Assert.Equal(2, ui.Window.GetVisualDescendants().OfType<TextBlock>().Count(text => text.Text == "◐" && text.IsEffectivelyVisible));
        Assert.True(ui.Find<Button>("Stage " + ui.Ui.Changes.Working[0].Path).IsEffectivelyVisible); // the selected row shows its hover action
        Assert.Equal("Commit 4 files to " + SampleRepository.Branch, ui.Ui.Commit.CommitLabel);
        Assert.True(ui.Find<Button>("Commit").IsEffectivelyEnabled);
        Assert.True(ui.Find<CheckBox>("Amend").IsEffectivelyEnabled);
        Assert.Equal("41/72", ui.Find<TextBlock>("Summary length").Text);
        ui.Render("changes-pane", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Conflicts_get_their_own_warning_section_above_staged()
    {
        using var ui = await StartAsync(git => WithFiles(git,
            new("src/Ledger/Transfers/TransferLimits.cs", null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true),
            new("src/Ledger/Accounts/AccountService.cs", null, GitFileState.Modified, GitFileState.Unmodified, false)));

        Assert.True(ui.Find<ListBox>("Conflicted files").IsEffectivelyVisible);
        Assert.Empty(ui.FindAll<Button>("Stage all")); // nothing unstaged
        Assert.Equal("Everything is staged", VisibleNote(ui));
        ui.Render("changes-conflicts", ThemeVariant.Dark);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_clean_working_tree_says_no_local_changes_and_the_commit_button_asks_for_staging(string theme)
    {
        using var ui = await StartAsync(git => WithFiles(git));

        Assert.True(ui.Find<StackPanel>("No local changes").IsEffectivelyVisible);
        Assert.Empty(ui.FindAll<ListBox>("Unstaged changes"));
        Assert.Equal("Stage changes to commit", ui.Ui.Commit.CommitLabel);
        Assert.False(ui.Find<Button>("Commit").IsEffectivelyEnabled);
        ui.Render("changes-empty", Theme(theme));
    }

    [AvaloniaFact]
    public async Task Nothing_staged_shows_the_staging_hint_under_the_staged_header()
    {
        using var ui = await StartAsync(git => WithFiles(git, new GitFileStatus(Settings, null, GitFileState.Unmodified, GitFileState.Modified, false)));

        Assert.Equal("Stage files or hunks to commit them", VisibleNote(ui));
        Assert.Empty(ui.FindAll<Button>("Unstage all"));
        ui.Render("changes-nothing-staged", ThemeVariant.Light);
    }

    [AvaloniaFact]
    public async Task The_summary_counter_turns_red_past_72_characters()
    {
        using var ui = await StartAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Commit summary"), new string('x', 60));
        var counter = ui.Find<TextBlock>("Summary length");
        Assert.Contains("long", counter.Classes);

        await ui.TypeAsync(ui.Find<TextBox>("Commit summary"), new string('y', 20));
        Assert.Equal("80/72", counter.Text);
        Assert.Contains("over", counter.Classes);
        Assert.DoesNotContain("long", counter.Classes);
        ui.Render("commit-summary-too-long", ThemeVariant.Dark);
    }

    [AvaloniaTheory]
    [InlineData(Key.Space)]
    [InlineData(Key.Enter)]
    public async Task Space_or_enter_stages_the_selected_file_and_the_selection_follows_it(Key key)
    {
        using var ui = await StartAsync();
        ui.Git.IndexHook = _ =>
        {
            var status = ui.Git.Statuses[SampleRepository.Root];
            ui.Git.Statuses[SampleRepository.Root] = status with
            {
                Files = status.Files.Select(file => file.Path == Settings ? file with { IndexState = GitFileState.Modified, WorkTreeState = GitFileState.Unmodified } : file).ToArray()
            };
            return Task.CompletedTask;
        };
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working.Single(entry => entry.Path == Settings);
        await ui.SettleAsync();
        RowOf(ui, "Unstaged changes", Settings).Focus();

        await ui.PressAsync(key);
        await ui.UntilAsync(() => ui.Ui.Changes.SelectedStaged?.Path == Settings);

        Assert.Equal(("stage", Settings), (ui.Git.IndexCalls[^1].Operation, Assert.Single(ui.Git.IndexCalls[^1].Paths)));
        Assert.Null(ui.Ui.Changes.SelectedWorking);
    }

    [AvaloniaFact]
    public async Task Ctrl_enter_commits_only_from_the_summary_or_description()
    {
        using var ui = await StartAsync();
        ui.Ui.Commit.Summary = "Validate limits";
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.SettleAsync();
        RowOf(ui, "Unstaged changes", ui.Ui.Changes.Working[0].Path).Focus();

        await ui.PressAsync(Key.Enter, RawInputModifiers.Control);
        await Task.Delay(50);
        Assert.Empty(ui.Git.CommitCalls);

        ui.Find<TextBox>("Commit description").Focus();
        await ui.PressAsync(Key.Enter, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Git.CommitCalls.Count == 1);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Typing_a_filter_narrows_the_lists_shows_what_is_hidden_and_escape_clears_it(string theme)
    {
        using var ui = await StartAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Filter changed files"), "*.cs");

        Assert.Equal(["src/Ledger/Accounts/AccountService.cs", "src/Ledger/Import/LegacyCsvImporter.cs"], ui.Find<ListBox>("Unstaged changes").Items.Cast<App.ViewModels.ChangeEntryViewModel>().Select(entry => entry.Path));
        Assert.Contains(ui.Window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "2 of 3" && text.IsEffectivelyVisible);
        Assert.Equal("Stage the 2 shown files", ToolTip.GetTip(ui.Find<Button>("Stage all")));
        Assert.True(ui.Find<Button>("Clear filter").IsEffectivelyVisible);
        ui.Render("changes-filtered", Theme(theme));

        await ui.PressAsync(Key.Escape);

        Assert.Equal(string.Empty, ui.Ui.Changes.Options.FilterText);
        Assert.Empty(ui.FindAll<Button>("Clear filter"));
        Assert.Equal(3, ui.Find<ListBox>("Unstaged changes").ItemCount);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task A_filter_that_hides_every_file_in_a_section_says_so()
    {
        using var ui = await StartAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Filter changed files"), "is:untracked");

        Assert.Empty(ui.FindAll<ListBox>("Unstaged changes"));
        Assert.Empty(ui.FindAll<Button>("Stage all"));
        var notes = ui.Window.GetVisualDescendants().OfType<App.Views.ChangesPaneView>().Single().GetVisualDescendants().OfType<TextBlock>().Where(text => text.Classes.Contains("note-row") && text.IsEffectivelyVisible).Select(text => text.Text);
        Assert.Equal(["No staged files match the filter", "No changed files match the filter"], notes);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Group_by_folder_shows_folder_rows_that_stage_their_files_and_open_and_close_with_the_arrow_keys(string theme)
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Group by folder");

        Assert.True(ui.Find<ToggleButton>("Group by folder").IsChecked);
        var folder = ui.Find<ListBox>("Unstaged changes").GetVisualDescendants().OfType<ListBoxItem>()
            .Single(item => item.DataContext is App.ViewModels.ChangeFolderViewModel { Path: "src/Ledger" });
        await ui.HoverAsync(folder);
        ui.Render("changes-tree", Theme(theme));

        await ui.ClickAsync("Stage folder src/Ledger");
        await ui.UntilAsync(() => ui.Git.IndexCalls.Count > 0);
        Assert.Equal(["src/Ledger/Accounts/AccountService.cs", "src/Ledger/Import/LegacyCsvImporter.cs", "src/Ledger/appsettings.Development.json"], ui.Git.IndexCalls[^1].Paths);

        var rows = ui.Find<ListBox>("Unstaged changes");
        await ui.ClickAsync(rows.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.DataContext is App.ViewModels.ChangeFolderViewModel { Path: "src/Ledger" }));
        Assert.Equal("src/Ledger", ui.Ui.Changes.Selection.Folder?.Path);
        await ui.PressAsync(Key.Left);
        Assert.Equal(1, rows.ItemCount);
        Assert.Same(ui.Ui.Changes.Selection.WorkingRow, rows.SelectedItem); // the closed folder stays selected in the list
        await ui.PressAsync(Key.Right); // the list kept the keyboard
        Assert.Equal(6, rows.ItemCount);
        Assert.Equal("src/Ledger", ui.Ui.Changes.Selection.Folder?.Path);
        await ui.PressAsync(Key.Down); // Up and Down still move through the rows
        Assert.Equal("Accounts", Assert.IsType<App.ViewModels.ChangeFolderViewModel>(rows.SelectedItem).Name);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Committing_clears_the_composer_selects_the_first_file_and_toasts_the_hash_and_branch()
    {
        using var ui = await StartAsync();
        ui.Git.CommitHook = _ =>
        {
            ui.Git.Statuses[SampleRepository.Root] = SampleRepository.Status() with
            {
                Files = SampleRepository.Status().Files.Where(file => file.HasWorkingTreeChange).Select(file => file with { IndexState = GitFileState.Unmodified }).ToArray()
            };
            return Task.CompletedTask;
        };
        await ui.TypeAsync(ui.Find<TextBox>("Commit summary"), "Validate limits");

        await ui.ClickAsync("Commit");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is { IsError: false } toast && toast.Message.StartsWith("Committed", StringComparison.Ordinal));

        Assert.Equal("Committed abc1234 to " + SampleRepository.Branch, ui.Ui.Overlay.Toast!.Message);
        Assert.Equal(string.Empty, ui.Ui.Commit.Summary);
        Assert.Equal(ui.Ui.Changes.Working[0], ui.Ui.Changes.SelectedWorking);
        Assert.Empty(ui.FindAll<ListBox>("Staged changes"));
        ui.Render("committed", ThemeVariant.Dark);
        BindingErrors.AssertNone();
    }
}
