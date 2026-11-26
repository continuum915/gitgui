using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The branch picker's REMOTE rows check the branch out.</summary>
public sealed class RemoteCheckoutPickerTests
{
    private const string Limits = "origin/feature/limits";

    private readonly Ui _ui = new();

    private BranchFilterViewModel Filter => _ui.BranchFilter;

    private static GitBranch Local(string name, bool current = false, string? upstream = null) =>
        new(name, "refs/heads/" + name, "1234567890abcdef") { IsCurrent = current, Upstream = upstream };

    private static GitBranch Remote(string name) =>
        new(name, "refs/remotes/" + name, "abcdef1234567890") { IsRemote = true, Remote = "origin", TipSubject = "limits" };

    private async Task OpenAsync(params GitBranch[] extra)
    {
        _ui.SidebarLists.IsActive = false;
        _ui.H.Git.Branches.AddRange([Local("main", current: true, upstream: "origin/main"), Remote("origin/main"), Remote(Limits), .. extra]);
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => Filter.Local.Count > 0);
    }

    private PickerBranchRow RemoteRow(string name) => Filter.Remote.Single(row => row.Name == name);

    [Fact]
    public async Task A_remote_row_says_what_it_creates_and_choosing_it_checks_it_out()
    {
        await OpenAsync();
        var row = RemoteRow(Limits);
        Assert.Equal("→ feature/limits", row.Hint);

        await Filter.ActivateCommand.ExecuteAsync(row);

        Assert.Equal([("feature/limits", Limits)], _ui.H.Git.CheckOutRemoteCalls);
        Assert.Equal("Created feature/limits from origin/feature/limits and switched to it", _ui.State.Message);
        Assert.False(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task Remote_branches_a_local_branch_already_tracks_are_not_listed()
    {
        await OpenAsync();

        Assert.Equal([Limits], Filter.Remote.Select(row => row.Name)); // origin/main is tracked by main
    }

    [Fact]
    public async Task Enter_checks_out_a_filtered_remote_row()
    {
        await OpenAsync();

        Filter.Filter = "fl";
        Assert.Empty(Filter.Local);
        Assert.True(RemoteRow(Limits).IsHighlighted);
        await Filter.ActivateHighlightedCommand.ExecuteAsync(null);

        Assert.Equal([("feature/limits", Limits)], _ui.H.Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task A_matching_remote_branch_comes_before_the_create_row()
    {
        await OpenAsync();

        Filter.Filter = "fl"; // matches origin/feature/limits, and is also a valid new name
        Assert.True(Filter.HasCreate);
        Assert.False(Filter.IsCreateHighlighted);
        Filter.Move(1);

        Assert.True(Filter.IsCreateHighlighted);
    }

    [Fact]
    public async Task Typing_a_remote_branchs_name_offers_it_rather_than_a_new_branch_from_here()
    {
        await OpenAsync();

        Filter.Filter = "feature/limits";

        Assert.False(Filter.HasCreate);
        Assert.True(RemoteRow(Limits).IsHighlighted);
    }

    [Fact]
    public async Task Arrow_keys_move_from_local_rows_to_remote_rows()
    {
        await OpenAsync();
        Assert.True(Filter.Local[0].IsHighlighted);

        Filter.Move(1);

        Assert.False(Filter.Local[0].IsHighlighted);
        Assert.True(RemoteRow(Limits).IsHighlighted);
    }

    [Fact]
    public async Task A_taken_name_asks_for_another_one_prefilled_with_the_remote()
    {
        await OpenAsync(Local("feature/limits", upstream: "origin/other"));
        var row = RemoteRow(Limits);
        Assert.Equal("feature/limits exists · choose a name", row.Hint);

        var run = Filter.ActivateCommand.ExecuteAsync(row);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        var form = Assert.IsType<RemoteCheckoutForm>(dialog.Body);
        Assert.Equal("Check out origin/feature/limits", dialog.Title);
        Assert.Contains("feature/limits already exists and tracks origin/other", dialog.Subtitle);
        Assert.Equal("feature/limits-origin", form.Name);
        Assert.Equal("git switch --create feature/limits-origin --track origin/feature/limits", dialog.Command);
        form.Name = "limits-2";
        Assert.Equal("git switch --create limits-2 --track origin/feature/limits", dialog.Command);
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await run;

        Assert.Equal([("limits-2", Limits)], _ui.H.Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task Cancelling_the_name_dialog_changes_nothing()
    {
        await OpenAsync(Local("feature/limits"));

        var run = Filter.ActivateCommand.ExecuteAsync(RemoteRow(Limits));
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        Assert.Contains("feature/limits already exists and tracks nothing", dialog.Subtitle);
        dialog.Buttons.Single(button => button.Result == "cancel").Command.Execute(null);
        await run;

        Assert.Empty(_ui.H.Git.CheckOutRemoteCalls);
        Assert.True(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task A_refusal_keeps_the_picker_open_and_warns()
    {
        await OpenAsync();
        _ui.H.Git.SwitchFailure = new GitCommandException(
            "Git refused to check out 'origin/feature/limits', so nothing was changed.",
            new GitCommandResult(1, "", "error: local changes would be overwritten"));

        await Filter.ActivateCommand.ExecuteAsync(RemoteRow(Limits));

        Assert.Contains("nothing was changed", _ui.State.Message);
        Assert.True(_ui.State.IsWarning);
        Assert.True(_ui.Branches.IsOpen);
    }
}
