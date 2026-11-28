using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The Add worktree dialog and its entry points.</summary>
public sealed class AddWorktreeTests
{
    private const string Main = @"C:\src\ledger";
    private const string Rounding = @"C:\src\ledger.rounding";

    private readonly Ui _ui = new();

    private FakeWorktrees Fake => _ui.H.Worktrees;

    private WorktreeAddViewModel Add => _ui.WorktreeAdd;

    private static GitBranch Local(string name, bool current = false, string? worktree = null) =>
        new(name, "refs/heads/" + name, "1234567890abcdef") { IsCurrent = current, WorktreePath = worktree };

    private static GitBranch Remote(string name) =>
        new(name, "refs/remotes/" + name, "abcdef1234567890") { IsRemote = true, Remote = "origin" };

    private async Task StartAsync()
    {
        _ui.H.Git.Branches.AddRange([Local("main", current: true), Local("feature/limits"), Local("fix/rounding", worktree: Rounding), Remote("origin/feature/fx-rates")]);
        Fake.Arrange(Main, "main", FakeWorktrees.Make(Rounding, "fix/rounding"));
        _ui.H.Git.AddRepository(Main, Harness.Status());
        _ui.H.Git.State = new AppState(Main, [Main]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Worktrees.Rows.Count == 2);
        await _ui.Branches.EnsureLoadedAsync();
    }

    private WorktreeBranchOption Option(WorktreeAddForm form, string label) => form.Options.Single(option => option.Label == label);

    [Fact]
    public async Task The_dialog_offers_free_branches_first_and_names_the_folder_after_the_branch()
    {
        await StartAsync();
        var (dialog, form) = Add.Dialog();

        Assert.Equal(["feature/limits", "origin/feature/fx-rates", "main", "fix/rounding"], form.Options.Select(option => option.Label));
        Assert.Equal("feature/limits", form.Selected?.Branch);
        Assert.Equal((@"C:\src", "ledger.limits"), (form.Location, form.FolderName)); // sibling of the main worktree
        Assert.True(form.OpenIt);
        Assert.Equal(@"git worktree add -- C:\src\ledger.limits feature/limits", dialog.Command);
        Assert.False(Option(form, "main").IsUsable);
        Assert.False(Option(form, "fix/rounding").IsUsable);
    }

    [Fact]
    public async Task A_main_worktree_at_a_drive_root_suggests_the_drive_itself_with_its_backslash()
    {
        // J:\ledger's parent is J:\, not "J:" (which Windows reads as the current folder on J).
        const string main = @"J:\ledger";
        _ui.H.Git.Branches.AddRange([Local("main", current: true), Local("feature/limits")]);
        Fake.Arrange(main, "main");
        _ui.H.Git.AddRepository(main, Harness.Status());
        _ui.H.Git.State = new AppState(main, [main]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await _ui.Branches.EnsureLoadedAsync();

        var (dialog, form) = Add.Dialog();

        Assert.Equal((@"J:\", "ledger.limits"), (form.Location, form.FolderName));
        Assert.Equal(@"git worktree add -- J:\ledger.limits feature/limits", dialog.Command);
    }

    [Fact]
    public async Task A_remote_branch_or_a_new_name_creates_a_branch()
    {
        await StartAsync();
        var (dialog, form) = Add.Dialog();

        form.ChooseCommand.Execute(Option(form, "origin/feature/fx-rates"));
        Assert.Equal("ledger.fx-rates", form.FolderName);
        Assert.Equal(@"git worktree add --track -b feature/fx-rates -- C:\src\ledger.fx-rates origin/feature/fx-rates", dialog.Command);

        form.Filter = "spike/audit";
        Assert.Equal("New branch spike/audit", form.Selected?.Label);
        Assert.Equal(@"git worktree add -b spike/audit -- C:\src\ledger.audit main", dialog.Command);
    }

    [Fact]
    public async Task A_branch_another_worktree_has_cannot_be_chosen_and_says_where_it_is()
    {
        await StartAsync();
        var (dialog, form) = Add.Dialog("fix/rounding");

        Assert.Equal("fix/rounding", form.Selected?.Branch);
        Assert.False(form.CanSubmit);
        Assert.StartsWith($"fix/rounding is checked out in the worktree at {Rounding}.", form.Problem);
        Assert.False(dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.CanExecute(null));
    }

    [Fact]
    public async Task A_folder_that_is_not_empty_disables_add()
    {
        await StartAsync();
        _ui.H.Create.Targets[@"C:\src\ledger.limits"] = CreateTargetState.NotEmpty;

        var (_, form) = Add.Dialog("feature/limits");

        Assert.False(form.CanSubmit);
        Assert.Equal(@"C:\src\ledger.limits already exists and is not empty.", form.Problem);
    }

    [Fact]
    public async Task Adding_runs_the_workflow_opens_the_worktree_and_reloads_the_list()
    {
        await StartAsync();

        var run = Add.ShowCommand.ExecuteAsync("feature/limits");
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: WorktreeAddForm });
        var form = (WorktreeAddForm)_ui.Overlay.Dialog!.Body!;
        form.SubmitCommand.Execute(null);
        await run;

        Assert.Equal([new GitWorktreeAdd(@"C:\src\ledger.limits", "feature/limits", WorktreeBranchMode.Existing)], Fake.AddCalls);
        Assert.Equal("Added worktree ledger.limits · on feature/limits", _ui.State.Message);
        Assert.Equal(@"C:\src\ledger.limits", _ui.Bar.ActiveRoot);
        await Ui.UntilAsync(() => _ui.Worktrees.Rows.Count == 3);
    }

    [Fact]
    public async Task Entry_points_menu_closes_and_palette_lists_add_worktree()
    {
        await StartAsync();
        _ui.Palette.IsOpen = true;
        _ui.Palette.Filter = "add worktree";
        Assert.Equal("Add worktree…", _ui.Palette.Rows[0].Label);
        _ui.Palette.IsOpen = false;

        _ui.Picker.IsOpen = true;
        var run = Add.ShowCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        Assert.False(_ui.Picker.IsOpen);
        _ui.Overlay.Dialog!.Close("cancel");
        await run;
        Assert.Empty(Fake.AddCalls);
    }
}
