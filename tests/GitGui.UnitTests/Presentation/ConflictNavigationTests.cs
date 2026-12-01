using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Fallbacks, the edited-since callout, F8, palette rows, row counts and labels.</summary>
public sealed class ConflictNavigationTests
{
    private const string First = "a.txt";
    private const string Second = "b.txt";
    private readonly Ui _ui = new();

    private static GitFileStatus Conflicted(string path) =>
        Harness.File(path, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true);

    private static GitRepositoryStatus Merging(params GitFileStatus[] files) =>
        Harness.Status(files) with { InProgressOperation = GitOperationKind.Merge, Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "feature" } };

    private static ConflictFile Kind(string path, ConflictFileKind kind) =>
        new(path, kind, null, new ConflictWorkingFile("h", ConflictEncoding.Utf8, "\n", false));

    private async Task<ConflictEditorViewModel> OpenAsync(ConflictFile first, ConflictFile? second = null)
    {
        _ui.H.ConflictFiles.Files[First] = first;
        _ui.H.ConflictFiles.Files[Second] = second ?? FakeConflicts.Text(Second, FakeConflicts.TwoRegions());
        _ui.H.Git.AddRepository(Harness.RepoA, Merging(Conflicted(First), Conflicted(Second)));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        return await ShowAsync(First);
    }

    private async Task<ConflictEditorViewModel> ShowAsync(string path)
    {
        _ui.Changes.SelectedWorking = _ui.Changes.Conflicts.Single(entry => entry.Path == path);
        var editor = Assert.IsType<ConflictEditorViewModel>(_ui.Workspace.MainContent);
        await Ui.UntilAsync(() => !editor.IsLoading);
        return editor;
    }

    [Theory]
    [InlineData(ConflictFileKind.Binary, "binary file")]
    [InlineData(ConflictFileKind.Filtered, "Git LFS")]
    [InlineData(ConflictFileKind.Submodule, "submodule")]
    public async Task A_file_the_editor_cannot_show_explains_why_and_offers_whole_sides(ConflictFileKind kind, string reason)
    {
        var editor = await OpenAsync(Kind(First, kind));

        Assert.True(editor.IsFallback);
        Assert.Contains(reason, editor.Panel.FallbackReason);
        Assert.True(editor.TakeTheirsCommand.CanExecute(null));
        Assert.Equal("Use merged branch", editor.Panel.TakeTheirsLabel);
        Assert.Equal("Use your branch for the whole file", editor.Panel.TakeOursName);
    }

    [Fact]
    public async Task Taking_a_whole_side_asks_then_checks_out_and_stages_it()
    {
        var editor = await OpenAsync(Kind(First, ConflictFileKind.Binary));

        var taking = editor.TakeTheirsCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        Assert.Equal($"git checkout --theirs -- {First} && git add -- {First}", _ui.Overlay.Dialog!.Command);
        _ui.Overlay.Dialog.Close(DialogViewModel.Confirmed);
        await taking;

        Assert.Equal([(First, ConflictSide.Theirs)], _ui.H.ConflictFiles.Sides);
        Assert.Contains(_ui.H.Git.IndexCalls, call => call.Operation == "stage" && call.Paths.SequenceEqual([First]));
        Assert.StartsWith($"Resolved '{First}'", _ui.Overlay.Toast!.Message);
    }

    [Theory]
    [InlineData(ConflictFileKind.NoMarkers, "No conflict markers left")]
    [InlineData(ConflictFileKind.OldGit, "needs Git 2.43")]
    public async Task No_markers_and_old_git_keep_todays_panel_with_a_note(ConflictFileKind kind, string reason)
    {
        var editor = await OpenAsync(Kind(First, kind));

        Assert.Contains(reason, editor.Panel.FallbackReason);
        Assert.False(editor.CanTakeSide);
        Assert.Equal(First, editor.Fallback.Path);
    }

    [Fact]
    public async Task An_edited_file_warns_and_can_show_the_users_version()
    {
        var editor = await OpenAsync(FakeConflicts.Text(First, FakeConflicts.TwoRegions(), edited: true));

        Assert.True(editor.EditedSinceConflict);
        Assert.True(editor.IsEditorShown);

        editor.ShowMineCommand.Execute(null);
        Assert.True(editor.IsFallback && editor.IsShowingMine && !editor.IsEditorShown);

        editor.ShowMineCommand.Execute(null);
        Assert.True(editor.IsEditorShown);
    }

    [Fact]
    public async Task F8_walks_open_regions_then_moves_to_the_next_file_and_back()
    {
        var editor = await OpenAsync(FakeConflicts.Text(First, FakeConflicts.TwoRegions()));
        var focused = new List<int>();
        editor.FocusRequested += (_, region) => focused.Add(region.Index);
        editor.Regions[0].PickCommand.Execute(RegionChoice.Current);

        _ui.Workspace.Changes.ConflictEditor.NextCommand.Execute(null);
        Assert.Equal([2], focused);

        _ui.Workspace.Changes.ConflictEditor.NextCommand.Execute(null);
        Assert.Equal(Second, _ui.Changes.SelectedWorking!.Path);
        var next = Assert.IsType<ConflictEditorViewModel>(_ui.Workspace.MainContent);
        await Ui.UntilAsync(() => next.IsEditor);
        var moved = new List<int>();
        next.FocusRequested += (_, region) => moved.Add(region.Index);

        // Arriving focused region 1 (before this test could listen), so F8 goes on to region 2 and Shift+F8 back to 1.
        _ui.Workspace.Changes.ConflictEditor.NextCommand.Execute(null);
        _ui.Workspace.Changes.ConflictEditor.PreviousCommand.Execute(null);
        Assert.Equal([2, 1], moved);

        _ui.Workspace.Changes.ConflictEditor.PreviousCommand.Execute(null);
        _ = _ui.Workspace.MainContent;
        Assert.Equal(First, _ui.Changes.SelectedWorking!.Path);
    }

    [Fact]
    public async Task Rows_show_settled_regions_and_unsaved_work()
    {
        var editor = await OpenAsync(
            FakeConflicts.Text(First, FakeConflicts.TwoRegions()),
            FakeConflicts.Text(Second, FakeConflicts.TwoRegions(), saved: ["B-main", null]));
        var first = _ui.Changes.Conflicts.Single(entry => entry.Path == First).ConflictRow!;
        var second = _ui.Changes.Conflicts.Single(entry => entry.Path == Second).ConflictRow!;
        await Ui.UntilAsync(() => second.Progress == "1/2");
        Assert.Equal("0/2", first.Progress);
        Assert.False(first.IsUnsaved);

        editor.Regions[1].PickCommand.Execute(RegionChoice.Both);

        Assert.Equal("1/2", first.Progress);
        Assert.True(first.IsUnsaved);
    }

    [Fact]
    public async Task The_palette_lists_the_editors_commands_while_it_is_shown()
    {
        await OpenAsync(FakeConflicts.Text(First, FakeConflicts.TwoRegions()));
        await Ui.UntilAsync(() => _ui.Workspace.Changes.ConflictEditor.Current!.IsEditor);

        var labels = PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace).ToDictionary(item => item.Label);

        Assert.Equal("Resolve every conflict first", labels["Mark resolved"].Reason!());
        Assert.Contains("Use your branch in every conflict in this file", labels.Keys);
        Assert.Contains("Use merged branch in every conflict in this file", labels.Keys);
        Assert.Contains("Use your branch in all files…", labels.Keys);
        Assert.Contains("Use merged branch in all files…", labels.Keys);
        Assert.Equal("F8", labels["Next conflict"].Shortcut);
        Assert.Contains("Save file", labels.Keys);
    }

    [Theory]
    [InlineData(GitOperationKind.CherryPick, "PICKED COMMIT", "0123456 Fix", "picked commit")]
    [InlineData(GitOperationKind.Revert, "REVERT", "undoes 0123456 Fix", "revert")]
    public void Cherry_pick_and_revert_name_the_incoming_side(GitOperationKind kind, string key, string detail, string name)
    {
        var status = Harness.Status() with { Operation = new GitOperationProgress(kind) { CurrentCommitId = "0123456789", CurrentSubject = "Fix" } };

        var labels = ConflictLabels.From(status);

        Assert.Equal(("YOUR BRANCH", "your branch", key, detail, name), (labels.OursKey, labels.Ours, labels.TheirsKey, labels.TheirsDetail, labels.Theirs));
    }

    [Fact]
    public void Conflicts_with_nothing_in_progress_are_your_edits_against_what_is_committed()
    {
        var labels = ConflictLabels.From(Harness.Status());

        Assert.Equal(("COMMITTED", "committed", "YOUR EDITS", "your edits"), (labels.OursKey, labels.Ours, labels.TheirsKey, labels.Theirs));
    }

    [Fact]
    public void A_pulls_restored_stash_names_the_left_side_as_pulled()
    {
        var status = Harness.Status() with
        {
            Branch = Harness.Status().Branch with { Upstream = "origin/main" },
            Uncommitted = new GitUncommittedConflict("0123456789abcdef", "On main: SmartGit: automatic stash on Pull.", "SmartGit: automatic stash on Pull.", IsAutostash: true, NewCommits: 10)
        };

        var labels = ConflictLabels.From(status);

        Assert.Equal(("PULLED", "origin/main · 10 new commits", "pulled"), (labels.OursKey, labels.OursDetail, labels.Ours));
        Assert.Equal(("YOUR EDITS", "stash@{0}", "your edits"), (labels.TheirsKey, labels.TheirsDetail, labels.Theirs));
        Assert.Equal(new ConflictMarkerLabels("PULLED origin/main · 10 new commits", "BASE", "YOUR EDITS stash@{0}"), labels.Markers);
    }

    [Fact]
    public async Task The_operation_bar_points_at_the_editor()
    {
        await OpenAsync(FakeConflicts.Text(First, FakeConflicts.TwoRegions()));

        Assert.Equal("Resolve each conflict below, then Mark resolved.", _ui.Operation.Hint);
    }
}
