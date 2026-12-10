using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Ignore… in the Changes list: which choices the dialog offers, when it is available, and what it writes.</summary>
public sealed class IgnoreDialogTests
{
    private static readonly IReadOnlyDictionary<IgnoreDestination, string?> NoLocations = new Dictionary<IgnoreDestination, string?>();

    private readonly Ui _ui = new();

    private static GitFileStatus Untracked(string path) => Harness.File(path, GitFileState.Untracked, GitFileState.Untracked);

    private static IgnoreForm Form(string? folder, params string[] paths) => new(paths, folder, IgnoreDestination.Repository, NoLocations);

    private static string[] Labels(IgnoreForm form) => [.. form.Patterns.Select(choice => choice.Label)];

    private ChangeEntryViewModel Row(string path) => _ui.Changes.WorkingList.Files.Single(entry => entry.Path == path);

    private void Select(params object[] rows)
    {
        _ui.Changes.Selection.WorkingRow = rows[0];
        _ui.Changes.Selection.Report(ChangeSection.Working, rows);
    }

    // Starts the request; it waits on the dialog, so it is not awaited here.
    private async Task<(DialogViewModel Dialog, IgnoreForm Form)> AskAsync()
    {
        _ = _ui.Changes.Ignore.RequestCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is DialogViewModel);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        return (dialog, Assert.IsType<IgnoreForm>(dialog.Body));
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    [Fact]
    public void One_file_offers_itself_its_folder_its_extension_and_custom_and_starts_on_the_file()
    {
        var form = Form(null, "logs/today.log");

        Assert.Equal(["This file", "The folder logs/", "Every .log file", "Custom"], Labels(form));
        Assert.Equal(["/logs/today.log"], form.Lines);
        Assert.Equal("Ignore today.log", form.Title);
        Assert.True(form.ShowsShareNote);
    }

    [Fact]
    public void Several_files_offer_a_folder_and_extension_only_when_they_share_one()
    {
        Assert.Equal(["These 2 files", "The folder a/", "Every .log file", "Custom"], Labels(Form(null, "a/x.log", "a/y.log")));
        Assert.Equal(["These 2 files", "Custom"], Labels(Form(null, "a/x.log", "b/y.txt")));
        Assert.Equal(["These 2 files", "Every .log file", "Custom"], Labels(Form(null, "x.log", "y.log"))); // files at the root have no folder to offer
        Assert.Equal(["/a/x.log", "/b/y.txt"], Form(null, "a/x.log", "b/y.txt").Lines);
        Assert.Equal("Ignore 2 files", Form(null, "a/x.log", "b/y.txt").Title);
    }

    [Fact]
    public void A_selected_folder_row_starts_on_the_folder_and_custom_takes_the_typed_lines()
    {
        var form = Form("build/out", "build/out/a.o", "build/out/b.o");
        Assert.Equal(["/build/out/"], form.Lines);

        form.Patterns.Single(choice => choice.IsCustom).IsSelected = true;
        Assert.Equal(["/build/out/a.o", "/build/out/b.o"], form.Lines); // prefilled with the first choice's lines

        form.CustomText = "# build output\r\n\r\n*.o\n  ";
        Assert.Equal(["# build output", "*.o"], form.Lines);

        form.CustomText = " ";
        Assert.False(form.HasLines);
    }

    [Fact]
    public async Task Ignore_is_offered_only_for_untracked_files_selected_in_changes()
    {
        await _ui.H.OpenAAsync(Untracked("a.log"), Untracked("b.log"), Harness.Modified("c.txt"), Harness.StagedModified("d.txt"));
        Assert.Equal("Select untracked files in Changes first.", _ui.Changes.Ignore.Hint);

        Select(Row("a.log"), Row("b.log"));
        Assert.Null(_ui.Changes.Ignore.Hint);
        Assert.True(_ui.Changes.Ignore.RequestCommand.CanExecute(null));

        Select(Row("a.log"), Row("c.txt"));
        Assert.Equal("Only untracked files can be ignored. Git keeps tracking a file it already tracks.", _ui.Changes.Ignore.Hint);
        Assert.False(_ui.Changes.Ignore.RequestCommand.CanExecute(null));

        _ui.Changes.SelectedStaged = _ui.Changes.Staged.Single();
        Assert.Equal("Select untracked files in Changes first.", _ui.Changes.Ignore.Hint);
    }

    [Fact]
    public async Task Confirming_writes_the_chosen_lines_where_chosen_and_remembers_the_place()
    {
        await _ui.H.OpenAAsync(Untracked("logs/a.log"), Untracked("logs/b.log"));
        Select(Row("logs/a.log"), Row("logs/b.log"));

        var (dialog, form) = await AskAsync();
        Assert.Equal("Ignore 2 files", dialog.Title);
        Assert.Equal(FakeIgnores.PathOf(Harness.RepoA, IgnoreDestination.Clone), form.Destinations.Single(choice => choice.Destination == IgnoreDestination.Clone).Path);
        form.Patterns.Single(choice => choice.Label == "Every .log file").IsSelected = true;
        form.Destinations.Single(choice => choice.Destination == IgnoreDestination.Clone).IsSelected = true;
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Ignores.AppendCalls.Count == 1 && _ui.State.Message.StartsWith("Added", StringComparison.Ordinal));

        Assert.Equal(IgnoreDestination.Clone, _ui.H.Ignores.AppendCalls[0].Destination);
        Assert.Equal(["*.log"], _ui.H.Ignores.AppendCalls[0].Lines);
        Assert.Equal("Added '*.log' to this clone's exclude file.", _ui.State.Message);
        Assert.Equal(IgnoreDestination.Clone, _ui.H.Git.SavedStates[^1].IgnoreDestination);

        Select(Row("logs/a.log"));
        var (again, next) = await AskAsync();
        Assert.Equal(IgnoreDestination.Clone, next.Destination); // the dialog opens where it last wrote
        Assert.False(next.ShowsShareNote);
        Choose(again, "cancel");
    }

    [Fact]
    public async Task Cancelling_writes_nothing_and_ignore_is_off_without_lines()
    {
        await _ui.H.OpenAAsync(Untracked("a.log"));
        Select(Row("a.log"));

        var (dialog, form) = await AskAsync();
        var ignore = dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed);
        form.Patterns.Single(choice => choice.IsCustom).IsSelected = true;
        form.CustomText = "";
        Assert.False(ignore.Command.CanExecute(null));
        form.CustomText = "/a.log";
        Assert.True(ignore.Command.CanExecute(null));

        Choose(dialog, "cancel");
        await Task.Delay(20);
        Assert.Empty(_ui.H.Ignores.AppendCalls);
    }

    [Fact]
    public void The_remembered_place_is_applied_at_startup_and_a_bad_value_falls_back_to_gitignore()
    {
        _ui.Changes.Ignore.Apply(IgnoreDestination.Global);
        Assert.Equal(IgnoreDestination.Global, _ui.Changes.Ignore.Destination);

        _ui.Changes.Ignore.Apply((IgnoreDestination)42);
        Assert.Equal(IgnoreDestination.Repository, _ui.Changes.Ignore.Destination);
    }
}
