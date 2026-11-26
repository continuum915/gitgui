using GitGui.App.ViewModels;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The case-only rule, the rename workflow's prechecks and plan, the dialog and the palette row.</summary>
public sealed class BranchRenameTests
{
    private const string TopicTip = "abcdef0123456789abcdef0123456789abcdef01";

    private readonly Ui _ui = new();

    private static GitBranch Branch(string name, bool current = false, string? worktree = null, string tip = "1234567890abcdef", string? upstream = null) =>
        new(name, "refs/heads/" + name, tip) { IsCurrent = current, WorktreePath = worktree, Upstream = upstream, TipSubject = $"Tip of {name}" };

    private async Task OpenAsync(GitRepositoryStatus? status = null, params GitBranch[] branches)
    {
        _ui.H.Git.Branches.AddRange(branches.Length == 0 ? [Branch("main", current: true), Branch("topic", tip: TopicTip, upstream: "origin/topic")] : branches);
        _ui.H.Git.AddRepository(Harness.RepoA, status ?? Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    private Task<OperationOutcome> RenameAsync(string name, string newName, string tip = TopicTip)
    {
        var snapshot = _ui.H.Sessions.Current!;
        return _ui.H.BranchEdits.RenameAsync(new RenameBranchRequest(snapshot.Session.Id, snapshot.Revision, name, tip, newName));
    }

    // Starts the request; it waits on the dialog, so it is not awaited here.
    private async Task<(DialogViewModel Dialog, BranchRenameForm Form)> AskAsync(BranchRowViewModel? row)
    {
        _ = _ui.BranchRename.ShowCommand.ExecuteAsync(row);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchRenameForm });
        var dialog = _ui.Overlay.Dialog!;
        return (dialog, (BranchRenameForm)dialog.Body!);
    }

    private static DialogButton Button(DialogViewModel dialog, string result) => dialog.Buttons.Single(button => button.Result == result);

    private IEnumerable<PaletteItem> Palette() => PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace);

    [Theory]
    [InlineData("Feature", "feature", true)]
    [InlineData("feature/X", "Feature/x", true)]
    [InlineData("feature", "feature", false)]
    [InlineData("feature", "feature2", false)]
    [InlineData("a", "b", false)]
    public void Case_only_means_equal_ignoring_case_but_different_ordinally(string oldName, string newName, bool expected) =>
        Assert.Equal(expected, BranchRename.IsCaseOnly(oldName, newName));

    [Fact]
    public async Task Renaming_runs_m_and_toasts_the_new_name()
    {
        await OpenAsync();

        var outcome = await RenameAsync("topic", " topic-2 ");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Renamed topic to topic-2", outcome.Message);
        Assert.Equal([("topic", "topic-2", false)], _ui.H.Git.RenameCalls);
    }

    [Fact]
    public async Task A_case_only_rename_uses_M_only_when_the_sole_clash_is_the_branch_itself()
    {
        await OpenAsync(null, Branch("main", current: true), Branch("Topic", tip: TopicTip));
        Assert.True((await RenameAsync("Topic", "topic")).IsSuccess);
        Assert.Equal(("Topic", "topic", true), _ui.H.Git.RenameCalls[^1]);

        // Another branch already has the name in another case: plain -m, so Git refuses rather than overwrite it.
        _ui.H.Git.Branches.Add(Branch("TOPIC2"));
        _ui.H.Git.Branches.Add(Branch("Topic2", tip: TopicTip));
        Assert.True((await RenameAsync("Topic2", "topic2")).IsSuccess);
        Assert.Equal(("Topic2", "topic2", false), _ui.H.Git.RenameCalls[^1]);
    }

    [Fact]
    public async Task A_taken_name_is_refused_up_front_and_never_forced()
    {
        await OpenAsync();

        var outcome = await RenameAsync("topic", "main");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("A branch named 'main' already exists", outcome.Message);
        Assert.Empty(_ui.H.Git.RenameCalls);
    }

    [Fact]
    public async Task Invalid_gone_moved_and_unchanged_names_are_refused_up_front()
    {
        await OpenAsync();
        _ui.H.Git.InvalidBranchNames.Add("a..b");

        Assert.Contains("is not a valid branch name", (await RenameAsync("topic", "a..b")).Message);
        Assert.Contains("no longer exists", (await RenameAsync("gone", "x")).Message);
        Assert.Contains("has moved since you chose it", (await RenameAsync("topic", "x", tip: "0000000")).Message);
        Assert.Contains("already has that name", (await RenameAsync("topic", "topic")).Message);
        Assert.Empty(_ui.H.Git.RenameCalls);
    }

    [Fact]
    public async Task The_branch_being_rebased_in_the_open_worktree_is_refused_but_another_branch_is_not()
    {
        var rebasing = Harness.Status() with
        {
            InProgressOperation = GitOperationKind.Rebase,
            Operation = new GitOperationProgress(GitOperationKind.Rebase) { Branch = "topic" }
        };
        await OpenAsync(rebasing, Branch("main"), Branch("topic", tip: TopicTip), Branch("other", tip: TopicTip));

        var refused = await RenameAsync("topic", "topic-2");
        var renamed = await RenameAsync("other", "other-2");

        Assert.Equal(OperationStatus.Rejected, refused.Status);
        Assert.Contains("'topic' is being rebased", refused.Message);
        Assert.True(renamed.IsSuccess, renamed.Message);
        Assert.Equal([("other", "other-2", false)], _ui.H.Git.RenameCalls);
    }

    [Fact]
    public async Task Git_refusing_is_a_warning_with_its_details()
    {
        await OpenAsync();
        _ui.H.Git.RenameFailure = new GitCommandException("Git did not rename 'topic', so nothing was changed.", new GitCommandResult(128, string.Empty, "fatal: branch refs/heads/topic is being rebased at C:/x"), isRefusal: true);

        var outcome = await RenameAsync("topic", "topic-2");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("is being rebased", outcome.Details);
    }

    [Fact]
    public void The_dialog_prefills_the_name_and_shows_the_command_and_callouts()
    {
        var branch = Branch("feature/x", tip: TopicTip, upstream: "origin/feature/x", worktree: @"C:\src\wt");

        var (dialog, form) = BranchRenameViewModel.Dialog(branch, ["main"]);

        Assert.Equal("Rename branch feature/x", dialog.Title);
        Assert.Equal("Tip abcdef01 · Tip of feature/x", dialog.Subtitle);
        Assert.Equal("feature/x", form.Name);
        Assert.Equal(
            ["It still tracks origin/feature/x. Push keeps updating origin/feature/x; the remote branch is not renamed.", @"The worktree at C:\src\wt follows the new name."],
            dialog.Callouts.Select(callout => callout.Text));
        Assert.False(Button(dialog, DialogViewModel.Confirmed).Command.CanExecute(null)); // unchanged

        form.Name = "feature/y";

        Assert.Equal("git branch -m -- feature/x feature/y", dialog.Command);
        Assert.True(Button(dialog, DialogViewModel.Confirmed).Command.CanExecute(null));
        Assert.Null(form.Problem);
    }

    [Fact]
    public void The_dialog_explains_invalid_and_taken_names_and_shows_M_for_a_case_only_rename()
    {
        var (dialog, form) = BranchRenameViewModel.Dialog(Branch("Feature"), ["main"]);
        var rename = Button(dialog, DialogViewModel.Confirmed);

        form.Name = "a..b";
        Assert.StartsWith("'a..b' is not a valid branch name", form.Problem);
        Assert.False(rename.Command.CanExecute(null));

        form.Name = "main";
        Assert.Equal("A branch named 'main' already exists. Choose another name.", form.Problem);
        Assert.False(rename.Command.CanExecute(null));

        form.Name = "";
        Assert.Null(form.Problem);
        Assert.False(rename.Command.CanExecute(null));

        form.Name = "feature";
        Assert.Equal("git branch -M -- Feature feature", dialog.Command);
        Assert.True(rename.Command.CanExecute(null));
        Assert.Empty(dialog.Callouts); // no upstream, no other worktree
    }

    [Fact]
    public async Task Confirming_from_a_row_renames_that_branch_toasts_and_reloads_the_lists()
    {
        await OpenAsync();
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Count == 2);
        var topic = _ui.SidebarLists.Branches.Single(row => row.Name == "topic");
        Assert.Same(_ui.Branches.Edit, topic.Edit);

        var (dialog, form) = await AskAsync(topic.Row);
        form.Name = "topic-2";
        Button(dialog, DialogViewModel.Confirmed).Command.Execute(null);
        await Ui.UntilAsync(() => _ui.H.Git.RenameCalls.Count == 1 && _ui.State.Message?.StartsWith("Renamed", StringComparison.Ordinal) == true);

        Assert.Equal("Renamed topic to topic-2", _ui.State.Message);
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Any(row => row.Name == "topic-2"));
    }

    [Fact]
    public async Task Enter_renames_only_when_the_name_allows_it()
    {
        var (dialog, form) = BranchRenameViewModel.Dialog(Branch("topic"), []);

        form.SubmitCommand.Execute(null);
        Assert.False(dialog.IsClosed);

        form.Name = "topic-2";
        form.SubmitCommand.Execute(null);
        Assert.Equal(DialogViewModel.Confirmed, await dialog.Result);
    }

    [Fact]
    public async Task The_palette_renames_the_current_branch()
    {
        await OpenAsync();

        var item = Palette().Single(item => item.RecentKey == "Rename the current branch…");
        Assert.Equal("Rename main…", item.Label);
        Assert.Null(item.Reason!());

        item.Command.Execute(item.Parameter);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchRenameForm });
        Assert.Equal("Rename branch main", _ui.Overlay.Dialog!.Title);
        var form = (BranchRenameForm)_ui.Overlay.Dialog.Body!;
        form.Name = "trunk";
        Button(_ui.Overlay.Dialog, DialogViewModel.Confirmed).Command.Execute(null);
        await Ui.UntilAsync(() => _ui.H.Git.RenameCalls.Count == 1);

        Assert.Equal(("main", "trunk", false), _ui.H.Git.RenameCalls[0]);
    }

    [Fact]
    public async Task The_palette_row_is_dimmed_with_its_reason()
    {
        Assert.Equal("Open a repository first.", Palette().Single(item => item.RecentKey == "Rename the current branch…").Reason!());

        var detached = Harness.Status() with { Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0) };
        await OpenAsync(detached);
        var item = Palette().Single(item => item.RecentKey == "Rename the current branch…");

        Assert.Equal("Rename the current branch…", item.Label);
        Assert.Equal("HEAD is detached: no branch is checked out to rename.", item.Reason!());
        Assert.False(item.Command.CanExecute(item.Parameter));
    }

    [Fact]
    public async Task The_sidebar_row_menu_explains_why_delete_is_unavailable()
    {
        await OpenAsync(null, Branch("main", current: true), Branch("held", worktree: @"C:\src\held"), Branch("topic"));
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Count == 3);
        var rows = _ui.SidebarLists.Branches.ToDictionary(row => row.Name);

        Assert.StartsWith("This is the branch you are on", rows["main"].DeleteTooltip);
        Assert.Equal(@"Checked out in the worktree at C:\src\held, so it cannot be deleted.", rows["held"].DeleteTooltip);
        Assert.Equal("Delete topic…", rows["topic"].DeleteTooltip);
        Assert.True(_ui.BranchRename.ShowCommand.CanExecute(rows["held"].Row)); // Rename is allowed
    }
}
