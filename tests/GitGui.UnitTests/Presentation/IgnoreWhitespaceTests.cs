using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Settings → Diffs → Ignore whitespace: one saved option for every diff and blame; hunk staging is off while it's on.</summary>
public sealed class IgnoreWhitespaceTests
{
    private const string Path = "src/Limits.cs";
    private const string Hunk = "@@ -1,3 +1,3 @@ class Limits\n a\n-b\n+B\n c\n";

    private readonly Ui _ui = new();

    private async Task ShowAsync(string diff)
    {
        _ui.H.Git.DiffContent = new GitDiffContent(GitDiffKind.Text, "diff --git a/x b/x\n--- a/x\n+++ b/x\n" + diff);
        await _ui.H.OpenAAsync(Harness.Modified(Path));
        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];
        await Ui.UntilAsync(() => !_ui.Diff.IsLoading && _ui.H.Git.DiffCalls.Count > 0);
    }

    [Fact]
    public async Task Turning_it_on_sets_the_shared_option_saves_it_and_reads_the_diff_again()
    {
        await ShowAsync(Hunk);
        var reads = _ui.H.Git.DiffCalls.Count;

        await _ui.Diff.Whitespace.ToggleCommand.ExecuteAsync(null);

        Assert.True(_ui.H.Whitespace.Ignore);
        await Ui.UntilAsync(() => _ui.H.Git.DiffCalls.Count > reads && !_ui.Diff.IsLoading);
        Assert.True(_ui.H.Git.SavedStates[^1].Settings!.IgnoreWhitespace);
    }

    [Fact]
    public async Task While_it_is_on_hunk_and_line_staging_are_off_with_a_note()
    {
        await ShowAsync(Hunk);
        Assert.True(_ui.Diff.Hunks.IsAvailable);

        await _ui.Diff.Whitespace.ToggleCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Diff.Notice is not null);

        Assert.False(_ui.Diff.Hunks.IsAvailable);
        Assert.Null(_ui.Diff.Hunks.Label);
        Assert.StartsWith("Staging hunks and lines is off while Ignore whitespace is on", _ui.Diff.Notice);
        _ui.Diff.Hunks.Toggle(_ui.Diff.Lines.First(line => line.IsAdded), extend: false);
        Assert.Null(_ui.Diff.Hunks.Picker.Hunk);

        await _ui.Diff.Whitespace.ToggleCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Diff.Notice is null);
        Assert.True(_ui.Diff.Hunks.IsAvailable);
    }

    [Fact]
    public async Task A_whitespace_only_change_says_so()
    {
        _ui.Diff.Whitespace.Apply(true);

        await ShowAsync("");

        await Ui.UntilAsync(() => _ui.Diff.Notice is not null);
        Assert.Equal("Only whitespace changed. Ignore whitespace is on (Settings → Diffs).", _ui.Diff.Notice);
    }

    [Fact]
    public async Task Blame_and_settings_show_the_same_option()
    {
        await _ui.Theme.LoadAsync();
        _ui.Shell.Settings.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Shell.Settings.Body is not null);

        await _ui.Blame.Options.ToggleWhitespaceCommand.ExecuteAsync(null);

        Assert.True(_ui.Shell.Settings.Body!.Whitespace.IgnoreWhitespace);
        Assert.True(_ui.Blame.Options.IgnoreWhitespace);
    }

    [Fact]
    public void Applying_the_saved_choice_does_not_save_or_reload()
    {
        _ui.Diff.Whitespace.Apply(true);

        Assert.True(_ui.H.Whitespace.Ignore);
        Assert.True(_ui.Blame.Options.IgnoreWhitespace);
        Assert.Empty(_ui.H.Git.SavedStates);
    }

    [Fact]
    public async Task Saving_the_file_tab_view_no_longer_writes_whitespace_there()
    {
        _ui.Diff.Whitespace.Apply(true);

        await _ui.Blame.Options.SetViewAsync(FileHistoryView.Blame);

        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > 0);
        Assert.False(_ui.H.Git.SavedStates[^1].FileHistory!.IgnoreWhitespace);
    }
}
