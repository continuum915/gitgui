using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class ChangesViewModelTests
{
    private readonly Ui _ui = new();

    [Fact]
    public async Task A_file_with_staged_and_unstaged_changes_appears_in_both_sections_with_distinct_comparisons()
    {
        await _ui.H.OpenAAsync(Harness.File("both.txt", GitFileState.Modified, GitFileState.Modified));

        var working = Assert.Single(_ui.Changes.Working);
        var staged = Assert.Single(_ui.Changes.Staged);

        Assert.Equal(GitDiffSide.WorkingTree, working.Comparison.Request.Side);
        Assert.Equal(GitDiffSide.Staged, staged.Comparison.Request.Side);
        Assert.Equal("Unstage", staged.ActionLabel);
        Assert.Equal("Stage", working.ActionLabel);
        Assert.Equal(1, _ui.Changes.WorkingCount);
        Assert.Equal(1, _ui.Changes.StagedCount);
        Assert.True(working.IsPartial);
        Assert.True(staged.IsPartial);
    }

    [Fact]
    public async Task A_selected_conflict_stays_selected_across_a_refresh_and_follows_the_file_once_resolved()
    {
        var conflicted = Harness.File("c.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true);
        await _ui.H.OpenAAsync(conflicted, Harness.Modified("m.txt"));
        _ui.Changes.SelectedWorking = _ui.Changes.Conflicts[0];

        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(conflicted, Harness.Modified("m.txt"), Harness.Modified("n.txt"));
        await _ui.H.Sessions.RefreshAsync();
        Assert.Equal(ChangeSection.Conflict, _ui.Changes.SelectedWorking?.Section);

        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.StagedModified("c.txt"), Harness.Modified("m.txt"));
        await _ui.H.Sessions.RefreshAsync();
        Assert.Null(_ui.Changes.SelectedWorking);
        Assert.Equal("c.txt", _ui.Changes.SelectedStaged?.Path);
    }

    [Fact]
    public async Task Conflicts_are_listed_separately_and_offer_no_stage_action()
    {
        await _ui.H.OpenAAsync(
            Harness.File("c.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true),
            Harness.Modified("m.txt"));

        Assert.True(_ui.Changes.HasConflicts);
        var conflict = Assert.Single(_ui.Changes.Conflicts);
        Assert.Null(conflict.ActionLabel);
        Assert.DoesNotContain(_ui.Changes.Working, entry => entry.Path == "c.txt");
        Assert.DoesNotContain(_ui.Changes.Staged, entry => entry.Path == "c.txt");
    }

    [Fact]
    public async Task Empty_states_are_explicit_text_not_fake_rows()
    {
        Assert.False(_ui.Changes.IsClean); // no repository: the window shows its own welcome state

        await _ui.H.OpenAAsync();
        Assert.True(_ui.Changes.IsClean);
        Assert.False(_ui.Changes.HasLists);
        Assert.Empty(_ui.Changes.Working);
        Assert.Empty(_ui.Changes.Staged);

        await RefreshWithAsync(Harness.Modified("x.txt"));
        Assert.False(_ui.Changes.IsClean);
        Assert.True(_ui.Changes.ShowsStagedNote);   // "Stage files or hunks to commit them"
        Assert.False(_ui.Changes.ShowsWorkingNote);

        await RefreshWithAsync(Harness.StagedModified("x.txt"));
        Assert.False(_ui.Changes.ShowsStagedNote);
        Assert.True(_ui.Changes.ShowsWorkingNote);  // "Everything is staged"

        await RefreshWithAsync(Harness.File("c.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true));
        Assert.True(_ui.Changes.HasLists);
        Assert.Equal(1, _ui.Changes.ConflictCount);
        Assert.False(_ui.Changes.ShowsWorkingNote); // nothing is staged, so "Everything is staged" would be wrong
    }

    [Fact]
    public async Task Rows_split_the_path_into_name_and_folder_and_colour_the_status_letter()
    {
        await _ui.H.OpenAAsync(
            Harness.File("src/App/Program.cs", GitFileState.Unmodified, GitFileState.Modified),
            Harness.File("docs/new.md", GitFileState.Renamed, GitFileState.Unmodified, original: "docs/old.md"),
            Harness.File("gone.txt", GitFileState.Unmodified, GitFileState.Deleted),
            Harness.File("fresh.txt", GitFileState.Unmodified, GitFileState.Untracked));

        var program = _ui.Changes.Working.Single(entry => entry.Path == "src/App/Program.cs");
        Assert.Equal(("Program.cs", "src/App", "M"), (program.Name, program.Folder, program.Badge));
        Assert.True(program.IsModified);
        Assert.False(program.IsPartial);

        var renamed = Assert.Single(_ui.Changes.Staged);
        Assert.Equal("docs/old.md → docs/new.md", renamed.Tooltip);
        Assert.True(renamed.IsRenamed);
        Assert.True(renamed.IsStagedSide);

        var gone = _ui.Changes.Working.Single(entry => entry.Path == "gone.txt");
        Assert.Equal(string.Empty, gone.Folder);
        Assert.True(gone.IsDeleted);
        Assert.True(_ui.Changes.Working.Single(entry => entry.Path == "fresh.txt").IsAdded);
    }

    private async Task RefreshWithAsync(params GitFileStatus[] files)
    {
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(files);
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => _ui.Changes.Working.Count + _ui.Changes.Staged.Count + _ui.Changes.Conflicts.Count == files.Length);
    }

    [Fact]
    public async Task Staging_an_entry_targets_the_captured_session_even_after_another_open_failed()
    {
        await _ui.H.OpenAAsync(Harness.Modified("one.txt"));
        _ui.Bar.PendingPath = @"C:\somewhere\else";
        await _ui.Bar.OpenCommand.ExecuteAsync(null);
        var entry = _ui.Changes.Working.Single();

        await _ui.Changes.StageAllCommand.ExecuteAsync(null);
        entry.Command!.Execute(entry);

        Assert.All(_ui.H.Git.IndexCalls, call => Assert.Equal(Harness.RepoA, call.Root));
        Assert.NotEmpty(_ui.H.Git.IndexCalls);
    }

    [Fact]
    public async Task Stage_all_sends_only_the_visible_working_tree_files_and_unstage_all_the_staged_ones()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"), Harness.Modified("b.txt"), Harness.StagedModified("s.txt"));

        await _ui.Changes.StageAllCommand.ExecuteAsync(null);
        await _ui.Changes.UnstageAllCommand.ExecuteAsync(null);

        Assert.Equal(["a.txt", "b.txt"], _ui.H.Git.IndexCalls[0].Paths);
        Assert.Equal(["s.txt"], _ui.H.Git.IndexCalls[1].Paths);
    }

    [Fact]
    public async Task Actions_are_unavailable_while_an_operation_runs_and_after_status_goes_stale()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        var entry = _ui.Changes.Working.Single();
        Assert.True(entry.Command!.CanExecute(entry));

        using (_ui.H.Coordinator.TryBegin("other"))
        {
            Assert.False(entry.Command.CanExecute(entry));
            Assert.False(_ui.Changes.StageAllCommand.CanExecute(null));
        }

        Assert.True(entry.Command.CanExecute(entry));
        _ui.H.Sessions.MarkStale();
        Assert.False(_ui.Changes.StageAllCommand.CanExecute(null));
    }

    [Fact]
    public async Task Selection_is_kept_across_refresh_and_the_diff_is_asked_to_reload_for_the_new_revision()
    {
        var a = await _ui.H.OpenAAsync(Harness.Modified("a.txt"), Harness.Modified("b.txt"));
        var selections = new List<ComparisonSelection?>();
        _ui.Changes.ComparisonSelected += (_, selection) => selections.Add(selection);

        _ui.Changes.SelectedWorking = _ui.Changes.Working.Single(entry => entry.Path == "b.txt");
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt"), Harness.Modified("b.txt"), Harness.Modified("c.txt"));
        await _ui.H.Sessions.RefreshAsync();

        Assert.Equal("b.txt", _ui.Changes.SelectedWorking!.Path);
        Assert.Equal(2, selections.Count);
        Assert.Equal(a.Revision, selections[0]!.Request.Revision);
        Assert.True(selections[1]!.Request.Revision > a.Revision);
        Assert.Equal("b.txt", selections[1]!.Request.Path);
    }

    [Fact]
    public async Task Selection_follows_a_file_from_the_working_tree_to_staged_and_back()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.Changes.SelectedWorking = _ui.Changes.Working.Single();
        var shown = new List<ComparisonSelection?>();
        _ui.Changes.ComparisonSelected += (_, selection) => shown.Add(selection);

        _ui.H.Git.IndexHook = _ =>
        {
            _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.StagedModified("a.txt"));
            return Task.CompletedTask;
        };
        await _ui.Changes.StageAllCommand.ExecuteAsync(null);

        Assert.Null(_ui.Changes.SelectedWorking);
        Assert.Equal("a.txt", _ui.Changes.SelectedStaged!.Path);
        Assert.Equal(GitDiffSide.Staged, shown.Last()!.Request.Side);

        _ui.H.Git.IndexHook = _ =>
        {
            _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt"));
            return Task.CompletedTask;
        };
        await _ui.Changes.UnstageAllCommand.ExecuteAsync(null);

        Assert.Equal("a.txt", _ui.Changes.SelectedWorking!.Path);
        Assert.Null(_ui.Changes.SelectedStaged);
        Assert.Equal(GitDiffSide.WorkingTree, shown.Last()!.Request.Side);
    }

    [Fact]
    public async Task A_selected_file_that_disappears_clears_the_selection_and_the_diff()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.Changes.SelectedWorking = _ui.Changes.Working.Single();
        var last = (ComparisonSelection?)new ComparisonSelection(null!, "sentinel");
        _ui.Changes.ComparisonSelected += (_, selection) => last = selection;

        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status();
        await _ui.H.Sessions.RefreshAsync();

        Assert.Null(_ui.Changes.SelectedWorking);
        Assert.Null(last);
    }

    [Fact]
    public async Task Selecting_in_one_section_clears_the_other()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"), Harness.StagedModified("s.txt"));

        _ui.Changes.SelectedWorking = _ui.Changes.Working.Single();
        _ui.Changes.SelectedStaged = _ui.Changes.Staged.Single();

        Assert.Null(_ui.Changes.SelectedWorking);
        Assert.Equal("s.txt", _ui.Changes.SelectedStaged!.Path);
    }

    [Fact]
    public async Task A_rejected_action_is_shown_to_the_user_with_guidance()
    {
        var a = await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt"), Harness.Modified("extra.txt"));
        Assert.Equal(a.Revision, _ui.H.Sessions.Current!.Revision);

        await _ui.Changes.StageAllCommand.ExecuteAsync(null);

        Assert.Contains("outside the app", _ui.State.Message);
        Assert.True(_ui.State.IsWarning);
        Assert.Empty(_ui.H.Git.IndexCalls);
    }

    [Fact]
    public async Task A_disposed_view_model_publishes_nothing_further()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        var raised = 0;
        _ui.Changes.PropertyChanged += (_, _) => raised++;

        _ui.Changes.Dispose();
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("a.txt"), Harness.Modified("b.txt"));
        await _ui.H.Sessions.RefreshAsync();

        Assert.Equal(0, raised);
        Assert.Single(_ui.Changes.Working);
    }

    [Fact]
    public async Task An_unexpected_git_exception_becomes_a_failed_outcome_shown_to_the_user()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.IndexHook = _ => throw new NotSupportedException("surprise");

        await _ui.Changes.StageAllCommand.ExecuteAsync(null);

        Assert.Contains("surprise", _ui.State.Message);
        Assert.True(_ui.State.IsError);
        Assert.False(_ui.H.Coordinator.IsBusy);
    }
}
