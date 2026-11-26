using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Every way into Compare sets the expected sides and shows the mode.</summary>
public sealed class CompareEntryPointTests
{
    private const string Other = @"C:\repos\a.other";
    private readonly Ui _ui = new();

    private CompareSidesViewModel Sides => _ui.Compare.Sides;

    private async Task OpenAsync()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        _ui.H.Worktrees.Arrange(Harness.RepoA, "main", FakeWorktrees.Make(Other, "feature/other"), FakeWorktrees.Make(@"C:\repos\gone", "gone", missing: true));
        _ui.H.Git.Branches.Add(new GitBranch("main", "refs/heads/main", "aaa") { IsCurrent = true });
        _ui.H.Git.Branches.Add(new GitBranch("spike", "refs/heads/spike", "ccc"));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await _ui.Worktrees.EnsureLoadedAsync();
    }

    private async Task UntilReadAsync(string b) =>
        await Ui.UntilAsync(() => _ui.Workspace.IsCompare && Sides.B.Selected?.Spec.Value == b && !_ui.Compare.IsLoading && _ui.Compare.Summary.Text.Length > 0);

    [Fact]
    public async Task A_worktree_row_compares_with_that_worktree()
    {
        await OpenAsync();

        Sides.CompareWithWorktreeCommand.Execute(Other);

        await UntilReadAsync(Other);
        Assert.Equal(Harness.RepoA, Sides.A.Selected?.Spec.Value);
        Assert.Equal([(Harness.RepoA, true), (Other, true)], _ui.H.Compare.SnapshotCalls);
    }

    [Fact]
    public async Task A_branch_row_compares_with_that_branch_from_any_mode()
    {
        await OpenAsync();
        _ui.Workspace.ShowHistoryCommand.Execute(null);

        Sides.CompareWithBranchCommand.Execute("refs/heads/spike");

        await UntilReadAsync("refs/heads/spike");
        Assert.False(_ui.History.IsActive);
        Assert.Equal("spike", Sides.B.Selected?.Title);
    }

    [Fact]
    public async Task The_palette_pickers_show_compare_with_B_open_and_esc_closes_it()
    {
        await OpenAsync();
        var commands = PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace).ToArray();
        var pick = commands.Single(item => item.Label == "Compare with branch…");
        Assert.Contains(commands, item => item.Label == "Show Compare" && item.Shortcut == "Ctrl 3");

        pick.Command.Execute(pick.Parameter);

        Assert.True(_ui.Workspace.IsCompare);
        Assert.True(Sides.B.IsOpen);
        Assert.True(Sides.ClosePickers());
        Assert.False(Sides.B.IsOpen);
        Assert.False(Sides.ClosePickers());
    }

    [Fact]
    public async Task The_palette_offers_one_compare_row_per_other_worktree_that_still_exists()
    {
        await OpenAsync();

        var rows = PaletteSources.Worktrees(_ui.Worktrees, Sides).Where(item => item.Label.StartsWith("Compare ", StringComparison.Ordinal)).ToArray();

        var row = Assert.Single(rows);
        Assert.Equal("Compare with worktree other", row.Label);
        row.Command.Execute(row.Parameter);
        await UntilReadAsync(Other);
    }

    [Fact]
    public async Task A_missing_worktree_cannot_be_compared_and_says_why()
    {
        await OpenAsync();

        var gone = _ui.Worktrees.Rows.Single(row => row.IsMissing);
        var other = _ui.Worktrees.Rows.Single(row => row.Path == Other);

        Assert.False(gone.CanCompare);
        Assert.Equal(@"The folder C:\repos\gone is gone", gone.CompareTooltip);
        Assert.True(other.CanCompare);
    }

    [Fact]
    public async Task The_sidebar_row_is_selected_in_compare_mode_and_ctrl_3_shows_it()
    {
        await OpenAsync();
        var shortcuts = new WindowShortcuts(_ui.Overlay, _ui.Toolbar, _ui.Sidebar, _ui.Workspace);

        shortcuts.ShowCompare.Execute(null);

        Assert.True(_ui.Workspace.CompareRowSelected);
        Assert.False(_ui.Workspace.HistoryRowSelected);
        shortcuts.ShowChanges.Execute(null);
        Assert.False(_ui.Workspace.CompareRowSelected);
    }
}
