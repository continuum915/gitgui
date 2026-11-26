using GitGui.App.ViewModels;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Create a branch at a History commit (Start at, Track, Switch), the workflow's prechecks, the History menu and the palette row.</summary>
public sealed class BranchCreateAtTests
{
    private static readonly string Head = "3f2a91c0" + new string('0', 32);
    private static readonly string Older = "91ac4d27" + new string('0', 32);
    private readonly Ui _ui = new();

    private static GitCommitSummary Commit(string id, string subject, params GitCommitRef[] refs) =>
        new(id, subject, "Mara Okafor", DateTimeOffset.Now.AddHours(-2), []) { Refs = refs };

    private static GitCommitSummary Tagged() => Commit(Older, "Introduce options",
        new GitCommitRef("main", GitRefKind.LocalBranch), new GitCommitRef("v1.2", GitRefKind.Tag), new GitCommitRef("origin/feature/x", GitRefKind.RemoteBranch));

    private static GitBranch Local(string name, bool current = false) => new(name, "refs/heads/" + name, Head) { IsCurrent = current };

    private HistoryBranchActions Menu => _ui.History.BranchActions!;

    private async Task OpenAsync(GitRepositoryStatus? status = null)
    {
        _ui.H.Git.Log.AddRange([Commit(Head, "Validate daily transfer limit"), Tagged()]);
        _ui.H.Git.Branches.AddRange([Local("main", current: true), new GitBranch("origin/feature/x", "refs/remotes/origin/feature/x", Older) { IsRemote = true, Remote = "origin" }]);
        _ui.H.Git.Refs["refs/tags/v1.2"] = Older;
        _ui.H.Git.Refs["refs/remotes/origin/feature/x"] = Older;
        await _ui.H.OpenAAsync();
        _ui.H.Git.Statuses[Harness.RepoA] = status ?? (Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = Head } });
        await _ui.H.Sessions.RefreshAsync();
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 2);
    }

    private Task<OperationOutcome> CreateAsync(string name, BranchStart start, bool track = false, bool switchToIt = false, string? commitId = null)
    {
        var snapshot = _ui.H.Sessions.Current!;
        return _ui.H.BranchCreateAts.CreateAtAsync(new CreateBranchAtRequest(snapshot.Session.Id, snapshot.Revision, name, commitId ?? Older, start) { Track = track, SwitchToIt = switchToIt });
    }

    private static DialogButton Button(DialogViewModel dialog, string result) => dialog.Buttons.Single(button => button.Result == result);

    private IEnumerable<PaletteItem> Palette() => PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace);

    [Fact]
    public void Starts_are_the_commit_then_tags_then_remote_branches_never_local_ones()
    {
        var starts = BranchStart.For(Tagged());

        Assert.Equal([Older, "refs/tags/v1.2", "refs/remotes/origin/feature/x"], starts.Select(start => start.Revision));
        Assert.Equal(["91ac4d27", "v1.2", "origin/feature/x"], starts.Select(start => start.Label));
        Assert.Equal([false, false, true], starts.Select(start => start.IsRemote));
        Assert.Equal([false, true, true], starts.Select(start => start.IsRef));
        Assert.Equal("feature/x", starts[2].ShortName);
        Assert.Equal(string.Empty, starts[1].ShortName);
    }

    [Theory]
    [InlineData(0, false, true, "git switch --create y --no-track 91ac4d27")]
    [InlineData(0, true, false, "git branch --no-track -- y 91ac4d27")] // Track never applies to a commit
    [InlineData(1, false, false, "git branch --no-track -- y v1.2")]
    [InlineData(1, true, true, "git switch --create y --no-track v1.2")]
    [InlineData(2, true, true, "git switch --create y --track origin/feature/x")]
    [InlineData(2, false, true, "git switch --create y --no-track origin/feature/x")]
    [InlineData(2, true, false, "git branch --track -- y origin/feature/x")]
    [InlineData(2, false, false, "git branch --no-track -- y origin/feature/x")]
    public void The_command_always_says_track_or_no_track(int start, bool track, bool switchToIt, string expected) =>
        Assert.Equal(expected, BranchStart.For(Tagged())[start].Command("y", track, switchToIt));

    [Fact]
    public void A_plain_commit_has_no_Start_at_and_an_empty_name()
    {
        var (dialog, form) = BranchCreateAtViewModel.Dialog(Commit(Head, "Validate daily transfer limit", new GitCommitRef("main", GitRefKind.LocalBranch, true)), new HashSet<string> { "main" });

        Assert.Equal("Create branch at 3f2a91c0", dialog.Title);
        Assert.Equal("Validate daily transfer limit", dialog.Subtitle);
        Assert.False(form.HasStarts);
        Assert.Single(form.Starts);
        Assert.Equal(string.Empty, form.Name);
        Assert.False(form.IsRemoteStart);
        Assert.True(form.SwitchToIt);
        Assert.Equal("git switch --create <name> --no-track 3f2a91c0", dialog.Command);
        Assert.Equal(["Cancel", "Create branch"], dialog.Buttons.Select(button => button.Label));
        Assert.False(Button(dialog, DialogViewModel.Confirmed).Command.CanExecute(null));

        form.Name = "main";
        Assert.Equal("A branch named 'main' already exists. Choose another name.", form.Problem);
        form.Name = "a..b";
        Assert.StartsWith("'a..b' is not a valid branch name.", form.Problem);
        form.Name = "save-me";
        form.SwitchToIt = false;
        Assert.Null(form.Problem);
        Assert.True(Button(dialog, DialogViewModel.Confirmed).Command.CanExecute(null));
        Assert.Equal("git branch --no-track -- save-me 3f2a91c0", dialog.Command);
    }

    [Fact]
    public void A_remote_start_fills_the_name_and_shows_Track_until_the_user_types_their_own()
    {
        var (dialog, form) = BranchCreateAtViewModel.Dialog(Tagged(), new HashSet<string> { "main" });

        Assert.True(form.HasStarts);
        Assert.Equal(["91ac4d27 (this commit)", "v1.2", "origin/feature/x"], form.Starts.Select(choice => choice.Text));
        Assert.True(form.Starts[0].IsSelected);

        form.Starts[0].IsSelected = false;
        form.Starts[2].IsSelected = true;
        Assert.Equal("feature/x", form.Name);
        Assert.True(form.IsRemoteStart);
        Assert.True(form.Track);
        Assert.Equal("Track origin/feature/x", form.TrackLabel);
        Assert.Equal("git switch --create feature/x --track origin/feature/x", dialog.Command);

        form.Track = false;
        Assert.Equal("git switch --create feature/x --no-track origin/feature/x", dialog.Command);

        form.Starts[2].IsSelected = false;
        form.Starts[1].IsSelected = true;
        Assert.Equal(string.Empty, form.Name); // the suggestion goes with the remote start
        Assert.False(form.IsRemoteStart);
        Assert.False(form.Tracks);

        form.Name = "release";
        form.Starts[1].IsSelected = false;
        form.Starts[2].IsSelected = true;
        Assert.Equal("release", form.Name); // a typed name stays
    }

    [Fact]
    public async Task Enter_creates_only_when_the_name_allows_it()
    {
        var (dialog, form) = BranchCreateAtViewModel.Dialog(Tagged(), new HashSet<string>());

        form.SubmitCommand.Execute(null);
        Assert.False(dialog.IsClosed);

        form.Name = "topic";
        form.SubmitCommand.Execute(null);
        Assert.Equal(DialogViewModel.Confirmed, await dialog.Result);
    }

    [Fact]
    public async Task Creating_without_switching_says_where_you_still_are()
    {
        await OpenAsync();

        var outcome = await CreateAsync("keep", BranchStart.Commit(Older));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Created keep at 91ac4d27. You are still on main.", outcome.Message);
        Assert.Equal(("keep", BranchStart.Commit(Older), false, false), _ui.H.Git.CreateAtCalls.Single());
    }

    [Fact]
    public async Task Creating_and_switching_says_the_changes_came_along_and_tracks_only_a_remote_start()
    {
        await OpenAsync(Harness.Status(Harness.Modified("a.txt"), Harness.Modified("b.txt")) with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = Head } });

        var remote = await CreateAsync("feature/x", BranchStart.Remote("origin/feature/x"), track: true, switchToIt: true);
        var tag = await CreateAsync("from-tag", BranchStart.Tag("v1.2"), track: true);

        Assert.Equal("Created feature/x at 91ac4d27 and switched to it · your 2 changes came with you", remote.Message);
        Assert.True(tag.IsSuccess, tag.Message);
        Assert.Equal([true, false], _ui.H.Git.CreateAtCalls.Select(call => call.Track));
    }

    [Fact]
    public async Task From_a_detached_HEAD_the_toast_says_HEAD_stays_detached()
    {
        await OpenAsync(Harness.Status() with { Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0) { HeadId = Head } });

        var outcome = await CreateAsync("rescue", BranchStart.Commit(Head), commitId: Head);

        Assert.Equal("Created rescue at 3f2a91c0. HEAD is still detached.", outcome.Message);
    }

    [Fact]
    public async Task Invalid_taken_and_gone_or_moved_starts_are_refused_up_front()
    {
        await OpenAsync();
        _ui.H.Git.InvalidBranchNames.Add("a..b");
        _ui.H.Git.Refs.Remove("refs/tags/v1.2");
        _ui.H.Git.Refs["refs/remotes/origin/feature/x"] = Head;

        Assert.StartsWith("'a..b' is not a valid branch name.", (await CreateAsync("a..b", BranchStart.Commit(Older))).Message);
        Assert.Equal(BranchRefusals.Taken("main"), (await CreateAsync("main", BranchStart.Commit(Older))).Message);
        Assert.Equal("The tag v1.2 no longer exists. Start at 91ac4d27 itself instead; nothing was created.", (await CreateAsync("y", BranchStart.Tag("v1.2"))).Message);
        Assert.Equal("origin/feature/x no longer points at 91ac4d27. Reopen History and choose again; nothing was created.", (await CreateAsync("y", BranchStart.Remote("origin/feature/x"))).Message);
        Assert.Equal("origin/gone no longer exists. Fetch to update the remote branches; nothing was created.", (await CreateAsync("y", BranchStart.Remote("origin/gone"))).Message);
        Assert.Empty(_ui.H.Git.CreateAtCalls);
    }

    [Fact]
    public async Task Switching_waits_for_an_operation_in_progress_but_creating_alone_does_not()
    {
        await OpenAsync(Harness.Status() with { InProgressOperation = GitOperationKind.Merge, Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = Head } });

        var switched = await CreateAsync("y", BranchStart.Commit(Older), switchToIt: true);
        var created = await CreateAsync("z", BranchStart.Commit(Older));

        Assert.Equal(BranchRefusals.InProgress(_ui.H.Sessions.Current!), switched.Message);
        Assert.True(created.IsSuccess, created.Message);
    }

    [Fact]
    public async Task Git_refusing_the_switch_is_a_warning_with_its_details()
    {
        await OpenAsync();
        _ui.H.Git.CreateAtFailure = new GitCommandException("Git did not create 'y' at 91ac4d27, so nothing was changed.",
            new GitCommandResult(1, string.Empty, "error: Your local changes to the following files would be overwritten by checkout"), isRefusal: true);

        var outcome = await CreateAsync("y", BranchStart.Commit(Older), switchToIt: true);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("would be overwritten", outcome.Details);
    }

    [Fact]
    public async Task The_History_menu_opens_the_dialog_creates_and_reloads_the_sidebar()
    {
        await OpenAsync();
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Count == 1);
        _ui.History.SelectedCommit = _ui.History.Commits[1];

        Assert.Null(Menu.Reason(_ui.History.SelectedCommit));
        Assert.StartsWith("Create a branch that starts at this commit", Menu.CreateTooltip);
        Menu.CreateCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchCreateAtForm });
        var dialog = _ui.Overlay.Dialog!;
        var form = (BranchCreateAtForm)dialog.Body!;
        Assert.Equal("Create branch at 91ac4d27", dialog.Title);
        form.Starts[0].IsSelected = false;
        form.Starts[2].IsSelected = true;
        form.SwitchToIt = false;
        Button(dialog, DialogViewModel.Confirmed).Command.Execute(null);
        await Ui.UntilAsync(() => _ui.State.Message?.StartsWith("Created", StringComparison.Ordinal) == true);

        Assert.Equal("Created feature/x at 91ac4d27. You are still on main.", _ui.State.Message);
        Assert.Equal(("feature/x", BranchStart.Remote("origin/feature/x"), true, false), _ui.H.Git.CreateAtCalls.Single());
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Count == 2);
    }

    [Fact]
    public async Task The_menu_item_and_palette_row_are_dimmed_without_a_selection_or_while_busy()
    {
        await OpenAsync();

        Assert.Equal("Select a commit first", Menu.Reason(null));
        Assert.False(Menu.CreateCommand.CanExecute(null));
        Assert.DoesNotContain(Palette(), item => item.RecentKey == "Create branch at a commit…");

        _ui.History.SelectedCommit = _ui.History.Commits[0];
        var item = Palette().Single(item => item.RecentKey == "Create branch at a commit…");
        Assert.Equal("Create branch at 3f2a91c0…", item.Label);
        Assert.Null(item.Reason!());
        Assert.True(item.Command.CanExecute(item.Parameter));

        using (_ui.H.Coordinator.TryBegin("other"))
        {
            await Ui.UntilAsync(() => Menu.Reason(_ui.History.SelectedCommit) is not null);
            Assert.Equal("Another operation is running.", item.Reason!());
            Assert.False(item.Command.CanExecute(item.Parameter));
        }
    }

    [Fact]
    public async Task The_palette_row_opens_the_dialog_for_the_selected_commit()
    {
        await OpenAsync();
        _ui.History.SelectedCommit = _ui.History.Commits[1];

        var item = Palette().Single(item => item.RecentKey == "Create branch at a commit…");
        item.Command.Execute(item.Parameter);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchCreateAtForm });

        Assert.Equal("Create branch at 91ac4d27", _ui.Overlay.Dialog!.Title);
        Assert.Equal(3, ((BranchCreateAtForm)_ui.Overlay.Dialog.Body!).Starts.Count);
    }
}
