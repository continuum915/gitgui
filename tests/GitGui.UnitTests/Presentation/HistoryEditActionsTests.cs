using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>History's row actions, the presets they open the editor with, and the palette rows.</summary>
public sealed class HistoryEditActionsTests
{
    private readonly Ui _ui = new();

    private static string Id(string subject) => FakeInteractiveRebase.Id(subject);

    private static GitCommitSummary Commit(string subject, params string[] parents) =>
        new(subject.Length == 40 ? subject : Id(subject), subject, "Ada", DateTimeOffset.Now, parents);

    /// <summary>
    /// HEAD "add e" → "add d" → merge "add m" (of "add x") → "add b" → root "add a" (History's log, newest first);
    /// the editor's default range is d and e after the merge.
    /// </summary>
    private async Task<HistoryEditActions> OpenAsync()
    {
        _ui.H.Git.Log.AddRange([
            Commit("add e", Id("add d")), Commit("add d", Id("add m")), Commit("add m", Id("add b"), Id("add x")),
            Commit("add x", Id("add b")), Commit("add b", Id("add a")), Commit("add a")]);
        _ui.H.InteractiveRebase.Default = FakeInteractiveRebase.Range(Id("add m"), "add d", "add e");
        await _ui.H.OpenAAsync();
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 6);
        return _ui.History.EditActions!;
    }

    private CommitRowViewModel Row(string subject) => _ui.History.Commits.Single(row => row.Subject == subject);

    [Fact]
    public async Task Only_this_branchs_commits_since_its_newest_merge_can_be_edited()
    {
        var actions = await OpenAsync();

        Assert.Null(actions.Reason(Row("add e"), RebaseAction.Reword));
        Assert.Null(actions.Reason(Row("add d"), RebaseAction.Drop));
        Assert.Equal("Merge commits can't be edited here", actions.Reason(Row("add m"), null));
        Assert.Equal("Only this branch's commits since its newest merge can be edited", actions.Reason(Row("add x"), null));
        Assert.Equal("Only this branch's commits since its newest merge can be edited", actions.Reason(Row("add b"), null));
        Assert.Equal("The first commit can't be rewritten", actions.Reason(Row("add a"), null));
        Assert.Equal("There is no editable commit before it to squash into", actions.Reason(Row("add d"), RebaseAction.Squash));
        Assert.Null(actions.Reason(Row("add e"), RebaseAction.Squash));
        Assert.False(actions.SquashCommand.CanExecute(Row("add d")));
        Assert.Equal("Edit commits from here…: open the plan editor with this commit in it", actions.Tooltip(Row("add e")));
    }

    [Fact]
    public async Task Reword_opens_the_editor_with_that_commit_reworded_and_the_cursor_in_its_message()
    {
        var actions = await OpenAsync();
        _ui.History.SelectedCommit = Row("add d");

        actions.RewordCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is RebasePlanForm { IsLoading: false, Range: not null });
        var form = (RebasePlanForm)_ui.Overlay.Dialog!.Body!;

        Assert.Equal(RebaseAction.Reword, form.Selection.Row?.Action);
        Assert.Equal("add d", form.Selection.Row?.Subject);
        Assert.True(form.FocusesMessage);
        Assert.True(form.Selection.IsEditable);
    }

    [Fact]
    public async Task Squash_widens_the_range_so_the_commit_it_folds_into_is_in_it()
    {
        await OpenAsync();
        var form = new RebasePlanForm(new RebasePlanContext("main", false, true, null, DateTimeOffset.Now), _ui.H.EditCommits, _ => { }, (_, _) => Task.CompletedTask);
        var c = FakeInteractiveRebase.Commit("add c", DateTimeOffset.Now);
        var b = FakeInteractiveRebase.Commit("add b", DateTimeOffset.Now);
        var a = FakeInteractiveRebase.Commit("add a", DateTimeOffset.Now);
        _ui.H.InteractiveRebase.Default = FakeInteractiveRebase.Range(b.Id, "add c", "add d") with { Starts = [c, b, a] };
        _ui.H.InteractiveRebase.Ranges[a.Id] = FakeInteractiveRebase.Range(a.Id, "add b", "add c", "add d");

        await form.LoadAsync(null, new RebasePlanPreset(c.Id, RebaseAction.Squash));

        Assert.Equal(["add b", "add c", "add d"], form.Rows.Rows.Select(row => row.Subject));
        Assert.True(form.Rows.Rows[1].IsFolded);
        Assert.Null(form.Problem);
    }

    [Fact]
    public async Task The_palette_offers_the_selected_commits_actions_in_history()
    {
        await OpenAsync();
        string[] Labels() => PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace).Select(item => item.Label).ToArray();

        Assert.Contains("Edit branch commits…", Labels());
        Assert.DoesNotContain(Labels(), label => label.StartsWith("Reword ", StringComparison.Ordinal));

        _ui.History.SelectedCommit = Row("add e");
        var hash = Row("add e").Hash;

        Assert.Contains($"Reword {hash}…", Labels());
        Assert.Contains($"Squash {hash} into previous…", Labels());
        Assert.Contains($"Drop {hash}…", Labels());
    }
}
