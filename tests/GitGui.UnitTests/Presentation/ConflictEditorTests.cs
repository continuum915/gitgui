using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The conflict editor's regions, drafts, Save, Mark resolved and the stale check.</summary>
public sealed class ConflictEditorTests
{
    private const string Path = "f.txt";
    private readonly Ui _ui = new();

    private static GitFileStatus Conflicted(string path) =>
        Harness.File(path, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true);

    private static GitRepositoryStatus Merging(params GitFileStatus[] files) =>
        Harness.Status(files) with { InProgressOperation = GitOperationKind.Merge, Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "feature" } };

    private async Task<ConflictEditorViewModel> OpenAsync(ConflictFile? file = null, params GitFileStatus[] more)
    {
        _ui.H.ConflictFiles.Files[Path] = file ?? FakeConflicts.Text(Path, FakeConflicts.TwoRegions());
        _ui.H.Git.AddRepository(Harness.RepoA, Merging([Conflicted(Path), .. more]));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.Changes.SelectedWorking = _ui.Changes.Conflicts.Single(entry => entry.Path == Path);
        var editor = Assert.IsType<ConflictEditorViewModel>(_ui.Workspace.MainContent);
        await Ui.UntilAsync(() => editor.IsEditor);
        return editor;
    }

    [Fact]
    public async Task A_text_conflict_shows_context_and_two_open_regions()
    {
        var editor = await OpenAsync();

        Assert.Equal(2, editor.Regions.Count);
        Assert.Equal("0/2 RESOLVED", editor.ProgressText);
        Assert.False(editor.MarkResolvedCommand.CanExecute(null));
        Assert.Equal(["a"], Assert.IsType<ConflictContextViewModel>(editor.Chunks[0]).Head.Select(line => line.Text));
        var first = editor.Regions[0];
        Assert.Equal("B-main", first.OursText);
        Assert.Equal("B-feat", first.TheirsText);
        Assert.Equal("Conflict 1 of 2", first.Title);
        Assert.True(first.ShowSideBySide);
    }

    [Fact]
    public async Task Picks_fill_the_result_and_a_pick_after_a_hand_edit_asks_first()
    {
        var editor = await OpenAsync();
        var region = editor.Regions[0];

        region.PickCommand.Execute(RegionChoice.BothIncomingFirst);
        Assert.Equal("B-feat\nB-main", region.Result);
        Assert.Equal("Conflict 1 of 2: kept both, merged branch first", region.Title);

        region.Result = "typed";
        Assert.True(region.IsEdited);
        region.PickCommand.Execute(RegionChoice.Current);
        Assert.True(region.HasPending);
        Assert.Equal("typed", region.Result);

        region.KeepEditsCommand.Execute(null);
        Assert.False(region.HasPending);
        Assert.Equal("typed", region.Result);

        region.PickCommand.Execute(RegionChoice.Current);
        region.ReplaceCommand.Execute(null);
        Assert.Equal("B-main", region.Result);
        Assert.Equal(RegionChoice.Current, region.Choice);

        region.UndoCommand.Execute(null);
        Assert.True(region.IsOpen);
        Assert.True(editor.IsDirty);
    }

    [Fact]
    public async Task Edit_starts_from_the_current_side_and_counts_as_a_hand_edit()
    {
        var editor = await OpenAsync();

        editor.Regions[1].EditCommand.Execute(null);

        Assert.Equal("E-main", editor.Regions[1].Result);
        Assert.True(editor.Regions[1].IsEdited);
    }

    [Fact]
    public async Task Mark_resolved_writes_the_merged_file_stages_it_and_moves_on()
    {
        var editor = await OpenAsync(more: Conflicted("g.txt"));
        editor.UseTheirsForAllCommand.Execute(null);
        Assert.True(editor.MarkResolvedCommand.CanExecute(null));
        _ui.H.ConflictFiles.Written = _ => _ui.H.Git.Statuses[Harness.RepoA] = Merging(Harness.File(Path, GitFileState.Modified, GitFileState.Unmodified), Conflicted("g.txt"));

        await editor.MarkResolvedCommand.ExecuteAsync(null);

        var write = Assert.Single(_ui.H.ConflictFiles.Writes);
        Assert.Equal("a\nB-feat\nc\nd\nE-feat\n", write.Text);
        Assert.Equal("h1", write.ExpectedHash);
        Assert.Contains(_ui.H.Git.IndexCalls, call => call.Operation == "stage" && call.Paths.SequenceEqual([Path]));
        Assert.Equal("Resolved 'f.txt' · 1 conflict left", _ui.Overlay.Toast!.Message);
        await Ui.UntilAsync(() => _ui.Changes.SelectedWorking?.Path == "g.txt");
    }

    [Fact]
    public async Task Save_writes_open_regions_as_markers_and_reads_the_file_again()
    {
        var editor = await OpenAsync();
        editor.Regions[0].PickCommand.Execute(RegionChoice.Current);
        var saved = FakeConflicts.Text(Path, FakeConflicts.TwoRegions(), hash: "h2", saved: ["B-main", null]);
        _ui.H.ConflictFiles.Written = _ => _ui.H.ConflictFiles.Files[Path] = saved;

        await editor.SaveCommand.ExecuteAsync(null);

        var write = Assert.Single(_ui.H.ConflictFiles.Writes);
        Assert.Equal("a\nB-main\nc\nd\n<<<<<<< YOUR BRANCH main\nE-main\n||||||| BASE\ne\n=======\nE-feat\n>>>>>>> MERGING IN feature\n", write.Text);
        Assert.DoesNotContain(_ui.H.Git.IndexCalls, call => call.Operation == "stage");
        Assert.False(editor.IsDirty);
        await Ui.UntilAsync(() => ReferenceEquals(editor.File, saved));
        Assert.Equal(RegionChoice.Current, editor.Regions[0].Choice);
    }

    [Fact]
    public async Task A_saved_result_is_shown_as_the_pick_it_equals()
    {
        var editor = await OpenAsync(FakeConflicts.Text(Path, FakeConflicts.TwoRegions(), saved: ["B-feat", null]));

        Assert.Equal(RegionChoice.Incoming, editor.Regions[0].Choice);
        Assert.True(editor.Regions[1].IsOpen);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public async Task Unsaved_work_survives_looking_at_another_file()
    {
        _ui.H.ConflictFiles.Files["g.txt"] = FakeConflicts.Text("g.txt", FakeConflicts.TwoRegions());
        var editor = await OpenAsync(more: Conflicted("g.txt"));
        editor.Regions[1].PickCommand.Execute(RegionChoice.Both);

        _ui.Changes.SelectedWorking = _ui.Changes.Conflicts.Single(entry => entry.Path == "g.txt");
        Assert.Equal("g.txt", Assert.IsType<ConflictEditorViewModel>(_ui.Workspace.MainContent).Path);
        Assert.Contains(Path, _ui.ConflictEditor.UnsavedPaths);
        _ui.Changes.SelectedWorking = _ui.Changes.Conflicts.Single(entry => entry.Path == Path);
        var again = Assert.IsType<ConflictEditorViewModel>(_ui.Workspace.MainContent);
        await Ui.UntilAsync(() => again.IsEditor);

        Assert.NotSame(editor, again);
        Assert.Equal("E-main\nE-feat", again.Regions[1].Result);
        Assert.True(again.IsDirty);
    }

    [Fact]
    public async Task A_file_changed_on_disk_asks_and_overwrites_only_when_told()
    {
        var editor = await OpenAsync();
        editor.UseOursForAllCommand.Execute(null);
        _ui.H.ConflictFiles.ChangedOnDisk.Add(Path);

        var marking = editor.MarkResolvedCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        Assert.Equal("f.txt changed outside the app since you opened it", _ui.Overlay.Dialog!.Title);
        Assert.Empty(_ui.H.ConflictFiles.Writes);

        _ui.Overlay.Dialog!.Close(DialogViewModel.Confirmed);
        await marking;

        Assert.True(Assert.Single(_ui.H.ConflictFiles.Writes).Overwrite);
    }

    [Fact]
    public async Task Reload_drops_the_unsaved_picks()
    {
        var editor = await OpenAsync();
        editor.UseOursForAllCommand.Execute(null);
        _ui.H.ConflictFiles.ChangedOnDisk.Add(Path);

        var saving = editor.SaveCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        _ui.Overlay.Dialog!.Close("reload");
        await saving;

        Assert.Empty(_ui.H.ConflictFiles.Writes);
        await Ui.UntilAsync(() => editor.Regions.All(region => region.IsOpen));
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public async Task The_layout_switch_changes_every_region()
    {
        var editor = await OpenAsync();

        await _ui.ConflictEditor.Layout.ShowInlineCommand.ExecuteAsync(null);
        await _ui.ConflictEditor.Layout.ToggleBaseCommand.ExecuteAsync(null);

        Assert.All(editor.Regions, region => Assert.True(region.ShowInline && region.ShowBase && !region.ShowSideBySide));
        Assert.Equal(new GitGui.Domain.App.ConflictLayout(true, true), _ui.H.Git.SavedStates[^1].ConflictLayout);
    }

    [Fact]
    public void Long_context_runs_fold_next_to_the_regions()
    {
        var lines = Enumerable.Range(1, 20).Select(n => new ConflictLine(n, $"l{n}")).ToArray();
        var context = new ConflictContextViewModel(lines, afterRegion: true, beforeRegion: true);

        Assert.True(context.IsFolded);
        Assert.Equal([1, 2, 3], context.Head.Select(line => line.Number));
        Assert.Equal([18, 19, 20], context.Tail.Select(line => line.Number));
        Assert.Equal("… 14 unchanged lines", context.FoldText);

        context.ExpandCommand.Execute(null);

        Assert.Equal(20, context.Head.Count);
        Assert.Empty(context.Tail);
    }

    [Fact]
    public void Labels_follow_the_operation()
    {
        var status = Harness.Status() with { Operation = new GitOperationProgress(GitOperationKind.Rebase) { Onto = "main", CurrentCommitId = "abcdef0123", CurrentSubject = "Add x" } };

        var labels = ConflictLabels.From(status);

        Assert.Equal(("UPSTREAM", "main", "YOUR COMMIT", "abcdef0 Add x"), (labels.OursKey, labels.OursDetail, labels.TheirsKey, labels.TheirsDetail));
        Assert.Equal("your commit", labels.Theirs);
    }
}
