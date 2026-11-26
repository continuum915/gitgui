using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Clicking a stash shows its header, files and diff in the main pane.</summary>
public sealed class StashDetailTests
{
    private const string UntrackedCommit = "ccc"; // FakeStash.Make's third parent

    private readonly Ui _ui = new();

    private StashesViewModel Stashes => _ui.Stashes;

    private StashDetailsViewModel Detail => _ui.Stashes.Detail;

    private static GitCommitSummary Summary(string id) => new(id, "stash", "Ann", DateTimeOffset.Now, []);

    private static GitCommitSummary Commit(int n) =>
        new($"{n:x8}aaaaaaaa", $"commit {n}", "Ann", new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero), n == 1 ? [] : [$"{n - 1:x8}aaaaaaaa"]);

    private static GitCommitFile Changed(string path, GitFileState state = GitFileState.Modified) => new(path, null, state) { Added = 3, Deleted = 1 };

    private void Holds(GitStash stash, params GitCommitFile[] files) =>
        _ui.H.Git.Details[stash.Id] = new GitCommitDetails(Summary(stash.Id), "stash", files);

    // Two stashes, newest first in the list: "audit log" (tracked + untracked files) above "older".
    private async Task<GitStash> OpenAsync(params GitFileStatus[] working)
    {
        var older = FakeStash.Make("older");
        var audit = FakeStash.Make("audit log", branch: "fix/rounding", id: "0123456789abcdef", untracked: true);
        _ui.H.Stash.Add(older, audit);
        Holds(audit, Changed("src/app.cs"), Changed("README.md"));
        Holds(older, Changed("old.txt"));
        _ui.H.Git.Details[UntrackedCommit] = new GitCommitDetails(Summary(UntrackedCommit), "untracked", [Changed("notes/todo.md", GitFileState.Added)]);
        for (var n = 2; n >= 1; n--)
        {
            _ui.H.Git.Log.Add(Commit(n));
        }

        await _ui.H.OpenAAsync(working);
        await Ui.UntilAsync(() => Stashes.Count == 2);
        return Stashes.Rows[0].Stash;
    }

    private async Task SelectAsync(int row)
    {
        Stashes.SelectCommand.Execute(Stashes.Rows[row]);
        await Ui.UntilAsync(() => Detail.Files.Count > 0 && _ui.Diff.Title.Contains("stash@"));
    }

    [Fact]
    public async Task Selecting_a_stash_shows_its_header_files_and_the_first_files_diff()
    {
        await OpenAsync(Harness.Modified("work.txt"));

        await SelectAsync(0);

        var content = Assert.IsType<StashDetailContent>(_ui.Workspace.MainContent);
        Assert.Same(Detail, content.Details);
        Assert.Equal("audit log", Detail.Message);
        Assert.Equal("on fix/rounding", Detail.Branch);
        Assert.Equal("2 hours ago", Detail.Age);
        Assert.Equal("0123456", Detail.Hash);
        Assert.Equal(["src/app.cs", "README.md", "notes/todo.md"], Detail.Files.Select(file => file.Path));
        Assert.Equal("src/app.cs", Detail.SelectedFile?.Path);
        Assert.Equal("src/app.cs  -  stash@{0}", _ui.Diff.Title);
        Assert.Equal("stash@{0}", _ui.Diff.Header?.Side);
        Assert.True(Stashes.Rows[0].IsSelected);
        Assert.False(Stashes.Rows[1].IsSelected);
    }

    [Fact]
    public async Task Untracked_files_saved_with_the_stash_are_listed_as_added()
    {
        await OpenAsync();

        await SelectAsync(0);

        var untracked = Detail.Files.Single(file => file.Path == "notes/todo.md");
        Assert.True(untracked.IsAdded);
        Assert.Equal("A", untracked.Badge);
    }

    [Fact]
    public async Task Picking_another_file_shows_its_diff()
    {
        await OpenAsync();
        await SelectAsync(0);

        Detail.SelectedFile = Detail.Files[2];

        await Ui.UntilAsync(() => _ui.Diff.Title == "notes/todo.md  -  stash@{0}");
    }

    [Fact]
    public async Task Selecting_a_stash_leaves_the_middle_pane_where_it_is_and_deselects_its_item()
    {
        await OpenAsync(Harness.Modified("work.txt"));
        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];

        await SelectAsync(0);

        Assert.True(_ui.Workspace.IsChanges);
        Assert.Null(_ui.Changes.SelectedWorking);
        Assert.False(_ui.Workspace.ChangesRowSelected);
    }

    [Fact]
    public async Task Selecting_a_change_clears_the_stash_selection()
    {
        await OpenAsync(Harness.Modified("work.txt"));
        await SelectAsync(0);

        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];

        Assert.False(Detail.HasStash);
        Assert.False(Stashes.Rows[0].IsSelected);
        Assert.IsType<DiffViewModel>(_ui.Workspace.MainContent);
        Assert.True(_ui.Workspace.ChangesRowSelected);
        await Ui.UntilAsync(() => _ui.Diff.Title.StartsWith("work.txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Selecting_a_commit_clears_the_stash_selection()
    {
        await OpenAsync();
        _ui.H.Git.Details[Commit(2).Id] = new GitCommitDetails(Commit(2), "message", [Changed("c.txt")]);
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 2);
        await SelectAsync(1);
        Assert.True(_ui.Workspace.IsHistory);

        _ui.History.SelectedCommit = _ui.History.Commits[0];

        Assert.False(Detail.HasStash);
        Assert.IsType<CommitDetailContent>(_ui.Workspace.MainContent);
        await Ui.UntilAsync(() => _ui.Diff.Title.StartsWith("c.txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_view_rows_return_to_changes_or_history()
    {
        await OpenAsync(Harness.Modified("work.txt"));
        await SelectAsync(0);

        _ui.Workspace.ShowChangesCommand.Execute(null);

        Assert.False(Detail.HasStash);
        Assert.IsType<DiffViewModel>(_ui.Workspace.MainContent);

        await SelectAsync(0);
        _ui.Workspace.ShowHistoryCommand.Execute(null);

        Assert.False(Detail.HasStash);
        Assert.IsType<MainPaneMessage>(_ui.Workspace.MainContent);
    }

    [Fact]
    public async Task A_refresh_of_the_working_tree_keeps_the_stash_shown()
    {
        await OpenAsync(Harness.Modified("work.txt"));
        await SelectAsync(0);

        await _ui.H.Sessions.RefreshAsync();

        Assert.True(Detail.HasStash);
        Assert.IsType<StashDetailContent>(_ui.Workspace.MainContent);
        Assert.Equal("src/app.cs  -  stash@{0}", _ui.Diff.Title);
    }

    [Fact]
    public async Task Apply_and_keep_from_the_header_keeps_the_stash_shown()
    {
        var stash = await OpenAsync();
        await SelectAsync(0);

        await Detail.Actions.ApplyCommand.ExecuteAsync(Detail.Stash);
        await Ui.UntilAsync(() => _ui.H.Stash.ListCalls >= 2);

        Assert.Equal((0, false), Assert.Single(_ui.H.Stash.ApplyCalls));
        Assert.Equal(stash.Id, Detail.Stash?.Id);
    }

    [Fact]
    public async Task The_shown_stash_follows_its_new_place_in_the_list()
    {
        var stash = await OpenAsync();
        await SelectAsync(0);

        _ui.H.Stash.Add(FakeStash.Make("newer"));
        Stashes.Reload();
        await Ui.UntilAsync(() => Stashes.Count == 3);

        Assert.Equal(stash.Id, Detail.Stash?.Id);
        Assert.Equal(1, Detail.Stash?.Index);
        Assert.True(Stashes.Rows[1].IsSelected);
    }

    [Fact]
    public async Task Dropping_the_shown_stash_returns_the_main_pane_to_changes()
    {
        await OpenAsync(Harness.Modified("work.txt"));
        await SelectAsync(0);

        _ = Detail.Actions.DropCommand.ExecuteAsync(Detail.Stash);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await Ui.UntilAsync(() => Stashes.Count == 1);

        Assert.False(Detail.HasStash);
        Assert.IsType<DiffViewModel>(_ui.Workspace.MainContent);
    }

    [Fact]
    public async Task Clicking_another_stash_while_one_loads_shows_the_latest_and_rows_stay_enabled()
    {
        await OpenAsync();
        var gate = new TaskCompletionSource();
        _ui.H.Git.HistoryHook = _ => gate.Task;

        Stashes.SelectCommand.Execute(Stashes.Rows[0]);
        Assert.True(Stashes.SelectCommand.CanExecute(Stashes.Rows[1]));
        Assert.True(_ui.StashActions.PopCommand.CanExecute(Stashes.Rows[1].Stash));
        Stashes.SelectCommand.Execute(Stashes.Rows[1]);
        gate.SetResult();
        await Ui.UntilAsync(() => Detail.Files.Count == 1);

        Assert.Equal("older", Detail.Message);
        Assert.Equal("old.txt", Detail.Files[0].Path);
    }

    [Fact]
    public async Task Opening_another_repository_clears_the_stash_at_once()
    {
        await OpenAsync();
        await SelectAsync(0);
        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status());
        var gate = new TaskCompletionSource();
        _ui.H.Stash.ListHook = _ => gate.Task;

        await _ui.H.Sessions.OpenAsync(Harness.RepoB);
        await Ui.UntilAsync(() => !Detail.HasStash);

        Assert.IsNotType<StashDetailContent>(_ui.Workspace.MainContent);
        gate.SetResult();
    }

    [Fact]
    public async Task A_stash_that_cannot_be_read_says_so()
    {
        await OpenAsync();
        _ui.H.Git.HistoryFailure = new InvalidOperationException("bad object");

        Stashes.SelectCommand.Execute(Stashes.Rows[0]);
        await Ui.UntilAsync(() => Detail.Notice is not null);

        Assert.Equal("Could not load this stash: bad object", Detail.Notice);
        Assert.Empty(Detail.Files);
        Assert.True(Detail.HasStash);
    }
}
