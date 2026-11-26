using GitGui.App.ViewModels;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The branch picker's filter, create row and keyboard model.</summary>
public sealed class BranchFilterTests
{
    private readonly Ui _ui = new();

    private BranchFilterViewModel Filter => _ui.BranchFilter;

    private static GitBranch Local(string name, bool current = false, string? worktree = null) =>
        new(name, "refs/heads/" + name, "1234567890abcdef") { IsCurrent = current, WorktreePath = worktree };

    private static GitBranch Remote(string name) => new(name, "refs/remotes/" + name, "1234567890abcdef") { IsRemote = true };

    private async Task OpenAsync(params GitFileStatus[] files)
    {
        _ui.SidebarLists.IsActive = false;
        _ui.H.Git.Branches.AddRange([Local("main", current: true), Local("feature/transfer-limits"), Local("fix/rounding", worktree: Harness.RepoB), Remote("origin/main")]);
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(files));
        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => Filter.Local.Count == 3);
    }

    [Theory]
    [InlineData("feature/transfer-limits", "ftl", true)]
    [InlineData("feature/transfer-limits", "FEAT", true)]
    [InlineData("feature/transfer-limits", "limits", true)]
    [InlineData("feature/transfer-limits", "zz", false)]
    [InlineData("main", "mian", false)] // order matters
    [InlineData("main", "", true)]
    public void Matching_is_a_case_insensitive_subsequence(string name, string filter, bool expected) =>
        Assert.Equal(expected, BranchFilterViewModel.Matches(name, filter));

    [Theory]
    [InlineData("feature/new-thing", true)]
    [InlineData("v2.4_fix", true)]
    [InlineData("has space", false)]
    [InlineData("-leading", false)]
    [InlineData("a..b", false)]
    [InlineData("ends/", false)]
    [InlineData("x.lock", false)]
    [InlineData("caf~e", false)]
    public void The_create_row_is_offered_only_for_plausible_names(string name, bool expected) =>
        Assert.Equal(expected, BranchNames.LooksValid(name));

    [Fact]
    public async Task Filtering_narrows_both_sections_and_a_new_name_offers_create_first()
    {
        await OpenAsync();

        Filter.Filter = "main";
        Assert.Equal(["main"], Filter.Local.Select(row => row.Name));
        Assert.Equal(["origin/main"], Filter.Remote.Select(row => row.Name));
        Assert.False(Filter.HasCreate); // "main" exists

        Filter.Filter = "spike/new";
        Assert.True(Filter.HasCreate);
        Assert.Equal("Create spike/new from main", Filter.CreateLabel);
        Assert.True(Filter.IsCreateHighlighted);

        Filter.Filter = "no such branch";
        Assert.False(Filter.HasCreate);
        Assert.True(Filter.ShowsNameHint);
    }

    [Fact]
    public async Task Arrows_move_the_highlight_over_actionable_rows_and_enter_switches_to_it()
    {
        await OpenAsync();

        Assert.True(Filter.Local[0].IsHighlighted);
        Filter.Move(1);
        Assert.True(Filter.Local[1].IsHighlighted);
        Filter.Move(5); // stops at the last row: the remote branches come after the local ones
        Assert.True(Filter.Remote[^1].IsHighlighted);
        Filter.Move(-Filter.Remote.Count - 1);
        Assert.True(Filter.Local[1].IsHighlighted);

        await Filter.ActivateHighlightedCommand.ExecuteAsync(null);

        Assert.Equal(["feature/transfer-limits"], _ui.H.Git.SwitchCalls);
        Assert.False(_ui.Branches.IsOpen);
        Assert.Equal("Switched to feature/transfer-limits", _ui.State.Message);
    }

    [Fact]
    public async Task When_text_matches_a_branch_and_is_also_a_valid_name_enter_prefers_the_branch()
    {
        await OpenAsync();
        Filter.Filter = "ftl"; // matches feature/transfer-limits, and "ftl" would also be a valid new name

        Assert.True(Filter.HasCreate);
        Assert.True(Filter.Local[0].IsHighlighted);
        Assert.False(Filter.IsCreateHighlighted);
        Filter.Move(1);
        Assert.True(Filter.IsCreateHighlighted); // the create row comes after the matches
        Filter.Move(-1);

        await Filter.ActivateHighlightedCommand.ExecuteAsync(null);

        Assert.Equal(["feature/transfer-limits"], _ui.H.Git.SwitchCalls);
        Assert.Empty(_ui.H.Git.CreateCalls);
    }

    [Fact]
    public async Task Enter_on_a_new_name_creates_and_switches_with_the_changes_noted()
    {
        await OpenAsync(Harness.Modified("a.txt"), Harness.Modified("b.txt"));
        Filter.Filter = "spike/new";

        await Filter.ActivateHighlightedCommand.ExecuteAsync(null);

        Assert.Equal(("spike/new", true), Assert.Single(_ui.H.Git.CreateCalls));
        Assert.Equal("Created and switched to spike/new · your 2 changes came with you", _ui.State.Message);
        Assert.False(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task A_branch_held_by_another_worktree_opens_it_and_the_current_branch_just_closes()
    {
        await OpenAsync();

        await Filter.ActivateCommand.ExecuteAsync(Filter.Local.Single(row => row.Name == "main"));
        Assert.False(_ui.Branches.IsOpen);

        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => Filter.Local.Count == 3);
        var held = Filter.Local.Single(row => row.Name == "fix/rounding");
        Assert.Equal("b", held.WorktreeName);
        await Filter.ActivateCommand.ExecuteAsync(held);

        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Harness.RepoB);
        Assert.Empty(_ui.H.Git.SwitchCalls);
        Assert.False(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task Opening_again_clears_the_filter_and_remote_rows_do_nothing()
    {
        await OpenAsync();
        Filter.Filter = "fix";
        await Filter.ActivateCommand.ExecuteAsync(Filter.Remote.FirstOrDefault() ?? new PickerBranchRow(new BranchRowViewModel(Remote("origin/x")), null));
        Assert.Empty(_ui.H.Git.SwitchCalls);

        _ui.Branches.IsOpen = false;
        _ui.Branches.IsOpen = true;

        Assert.Equal(string.Empty, Filter.Filter);
        Assert.Equal(3, Filter.Local.Count);
    }

    [Fact]
    public async Task Git_refusing_a_switch_is_a_warning_with_its_reason_in_details()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.SwitchFailure = new GitCommandException("Git did not switch branches.", new GitCommandResult(1, "", "error: Your local changes to the following files would be overwritten by checkout:\n\ta.txt"));

        await Filter.ActivateCommand.ExecuteAsync(Filter.Local.Single(row => row.Name == "feature/transfer-limits"));

        Assert.False(_ui.State.IsError);
        Assert.Equal(MessageSeverity.Warning, _ui.State.Severity);
        Assert.Contains("would be overwritten", _ui.State.Details);
        Assert.True(_ui.Branches.IsOpen); // the picker stays open so the user can choose again
    }
}
