using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The workspace region: mode switching, which source drives the diff, and main-pane content by type.</summary>
public sealed class WorkspaceViewModelTests
{
    private readonly Ui _ui = new();

    private static GitCommitSummary Commit(int n) =>
        new($"{n:x8}aaaaaaaa", $"commit {n}", "Ann", new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero), n == 1 ? [] : [$"{n - 1:x8}aaaaaaaa"]);

    private static GitFileStatus Conflicted(string path) =>
        Harness.File(path, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true);

    private async Task OpenAsync(int commits = 3, params GitFileStatus[] files)
    {
        for (var n = commits; n >= 1; n--)
        {
            _ui.H.Git.Log.Add(Commit(n));
        }

        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(files));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    private void AddDetails(int n, params GitCommitFile[] files) =>
        _ui.H.Git.Details[Commit(n).Id] = new GitCommitDetails(Commit(n), $"message {n}", files);

    [Fact]
    public async Task Switching_back_to_changes_restores_the_changes_diff_and_hides_the_commit_diff()
    {
        await OpenAsync(2, Harness.Modified("work.txt"));
        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];
        await Ui.UntilAsync(() => _ui.Diff.Lines.Count > 0);
        var workingTitle = _ui.Diff.Title;
        AddDetails(2, new GitCommitFile("old.txt", null, GitFileState.Modified));
        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 2);
        _ui.History.SelectedCommit = _ui.History.Commits[0];
        await Ui.UntilAsync(() => _ui.History.Details.Files.Count == 1);
        _ui.History.Details.SelectedFile = _ui.History.Details.Files[0];
        await Ui.UntilAsync(() => _ui.Diff.Title.Contains("old.txt"));

        _ui.History.IsActive = false;
        await Ui.UntilAsync(() => _ui.Diff.Title == workingTitle);

        Assert.True(_ui.Workspace.IsChanges);
    }

    [Fact]
    public async Task Selecting_in_changes_while_history_is_open_does_not_hijack_the_diff()
    {
        await OpenAsync(2, Harness.Modified("work.txt"));
        _ui.History.IsActive = true;
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 2);

        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];

        Assert.DoesNotContain("work.txt", _ui.Diff.Title);
    }

    [Fact]
    public async Task The_mode_commands_switch_between_changes_and_history_and_compare_stays_off()
    {
        await OpenAsync(2);
        var raised = new List<string?>();
        _ui.Workspace.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.True(_ui.Workspace.IsChanges);

        _ui.Workspace.ShowHistoryCommand.Execute(null);

        Assert.True(_ui.Workspace.IsHistory);
        Assert.False(_ui.Workspace.IsChanges);
        Assert.True(_ui.History.IsActive);
        Assert.Contains(nameof(WorkspaceViewModel.IsHistory), raised);
        Assert.Contains(nameof(WorkspaceViewModel.MainContent), raised);
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 2);

        _ui.Workspace.ShowChangesCommand.Execute(null);

        Assert.True(_ui.Workspace.IsChanges);
        Assert.False(_ui.History.IsActive);
    }

    [Fact]
    public async Task The_main_pane_shows_the_diff_for_a_change_and_the_conflict_editor_for_a_conflict()
    {
        await OpenAsync(1, Conflicted("c.txt"), Harness.Modified("m.txt"));
        Assert.Same(_ui.Diff, _ui.Workspace.MainContent);

        _ui.Changes.SelectedWorking = _ui.Changes.Conflicts[0];

        // No scripted conflict: the read says "not editable", so the editor shows today's panel as its fallback.
        var editor = Assert.IsType<ConflictEditorViewModel>(_ui.Workspace.MainContent);
        Assert.Same(editor, _ui.Workspace.MainContent);
        await Ui.UntilAsync(() => editor.IsFallback);
        Assert.Equal("c.txt", editor.Fallback.Path);
        Assert.Contains("merge tool", editor.Fallback.Guidance);
        Assert.Same(_ui.Diff, editor.Fallback.Diff);

        _ui.Changes.SelectedWorking = _ui.Changes.Working.Single(entry => entry.Path == "m.txt");

        Assert.Same(_ui.Diff, _ui.Workspace.MainContent);
    }

    [Fact]
    public async Task A_selected_conflict_does_not_replace_the_history_diff()
    {
        await OpenAsync(1, Conflicted("c.txt"));
        _ui.Changes.SelectedWorking = _ui.Changes.Conflicts[0];

        _ui.Workspace.ShowHistoryCommand.Execute(null);

        Assert.Same(MainPaneMessage.SelectCommit, _ui.Workspace.MainContent);
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 1);
        _ui.History.SelectedCommit = _ui.History.Commits[0];
        var detail = Assert.IsType<CommitDetailContent>(_ui.Workspace.MainContent);
        Assert.Same(_ui.Diff, detail.Diff);
    }

    [Fact]
    public async Task The_change_count_covers_every_listed_file_and_is_blank_when_clean()
    {
        Assert.Equal(string.Empty, _ui.Workspace.ChangeCountText);

        await OpenAsync(1, Conflicted("c.txt"), Harness.Modified("m.txt"), Harness.StagedModified("s.txt"));

        Assert.Equal("3", _ui.Workspace.ChangeCountText);
    }

    [Fact]
    public async Task A_file_with_staged_and_unstaged_edits_counts_once_on_the_tab()
    {
        await OpenAsync(1, Harness.File("both.txt", GitFileState.Modified, GitFileState.Modified));

        Assert.Equal(2, _ui.Changes.Working.Count + _ui.Changes.Staged.Count);
        Assert.Equal("1", _ui.Workspace.ChangeCountText);
    }
}
