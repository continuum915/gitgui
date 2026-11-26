using GitGui.App.ViewModels;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The dialog, plain force, check again, and the places that offer it.</summary>
public sealed class ForcePushDialogTests
{
    private const string Tracking = "refs/remotes/origin/main";
    private readonly Ui _ui = new();

    private ForcePushViewModel ForcePush => _ui.Remote.ForcePush;

    private static GitCommitSummary Commit(string id, string subject) => new(id.PadRight(40, '0'), subject, "Jonas", DateTimeOffset.Now.AddHours(-3), ["p"]);

    private async Task OpenAsync(bool upstream = true)
    {
        var status = Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", upstream ? "origin/main" : null, 1, 1) };
        _ui.H.Git.AddRepository(Harness.RepoA, status);
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.H.Git.Refs[Tracking] = "remote-tip";
        _ui.H.Git.Overwritten.AddRange([Commit("b81d07e", "their work"), Commit("a77b210", "mine")]);
        await Ui.UntilAsync(() => ForcePush.Hint is null == upstream);
    }

    private async Task<(DialogViewModel Dialog, ForcePushForm Form)> AskAsync()
    {
        _ = ForcePush.ShowCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: ForcePushForm });
        return (_ui.Overlay.Dialog!, (ForcePushForm)_ui.Overlay.Dialog!.Body!);
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    [Fact]
    public async Task Without_an_upstream_force_push_is_unavailable_and_says_why()
    {
        await OpenAsync(upstream: false);

        Assert.Equal("'main' has no upstream to replace. Use Push to publish it.", ForcePush.Hint);
        Assert.False(ForcePush.ShowCommand.CanExecute(null));
        Assert.Null(ForcePush.Offer());
    }

    [Fact]
    public async Task The_dialog_lists_what_the_remote_loses_and_shows_the_lease()
    {
        await OpenAsync();
        Assert.Equal("Force push main to origin/main…", ForcePush.Label);

        var (dialog, form) = await AskAsync();

        Assert.Equal("Force push main to origin/main", dialog.Title);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.Equal("These 2 commits on origin/main will be removed from the remote:", form.Header);
        Assert.Equal(["b81d07e their work", "a77b210 mine"], form.Rows.Select(row => $"{row.ShortId} {row.Subject}"));
        Assert.Equal("git push --force-with-lease=refs/heads/main:remote-tip origin refs/heads/main:refs/heads/main", dialog.Command);
        Assert.Equal(["Cancel", "Force push"], dialog.Buttons.Select(button => button.Label));
    }

    [Fact]
    public async Task Plain_force_turns_the_dialog_to_danger_and_back()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync();

        form.Plain = true;
        Assert.Equal(DialogTone.Danger, dialog.Tone);
        Assert.Equal(ForcePushForm.PlainWarning, Assert.Single(dialog.Callouts).Text);
        Assert.Equal("git push --force origin refs/heads/main:refs/heads/main", dialog.Command);

        form.Plain = false;
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.Empty(dialog.Callouts);
    }

    [Fact]
    public async Task Confirming_pushes_with_the_lease_and_reports()
    {
        await OpenAsync();
        var (dialog, _) = await AskAsync();

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Git.ForcePushCalls.Count == 1);
        await Ui.UntilAsync(() => _ui.State.Message.StartsWith("Force-pushed", StringComparison.Ordinal));

        Assert.Equal("remote-tip", _ui.H.Git.ForcePushCalls[0].ExpectedId);
        Assert.Equal("Force-pushed main to origin/main · replaced 2 commits", _ui.State.Message);
    }

    [Fact]
    public async Task A_lease_that_no_longer_holds_offers_a_fetch()
    {
        await OpenAsync();
        _ui.H.Git.ForcePushFailure = new GitCommandException("Force push was refused: the remote branch changed since you last fetched.", new GitCommandResult(1, "", "! [rejected] main -> main (stale info)"), isRefusal: true);
        var (dialog, _) = await AskAsync();

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast?.HasAction == true);

        Assert.True(_ui.Overlay.Toast!.IsWarning);
        Assert.Equal("Fetch", _ui.Overlay.Toast.Action!.Label);
        Assert.Same(_ui.Remote.FetchCommand, _ui.Overlay.Toast.Action.Command);
    }

    [Fact]
    public async Task Its_progress_shows_in_the_status_bar_and_a_cancel_after_sending_everything_offers_a_fetch()
    {
        await OpenAsync();
        _ui.H.Git.RemoteHook = new RemoteHold(RemoteHold.Writing(100)).HoldAsync;
        var (dialog, _) = await AskAsync();

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.StatusBar.Progress.Text == "Force push with lease · Writing objects 100% (3/3)");
        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Toast?.HasAction == true);

        Assert.StartsWith("Force push with lease was cancelled after sending everything.", _ui.Overlay.Toast!.Message);
        Assert.Equal("Fetch", _ui.Overlay.Toast.Action!.Label);
        Assert.Same(_ui.Remote.FetchCommand, _ui.Overlay.Toast.Action.Command);
    }

    [Fact]
    public async Task Fetch_and_check_again_rereads_the_plan()
    {
        await OpenAsync();
        var (_, form) = await AskAsync();
        _ui.H.Git.Refs[Tracking] = "newer-tip";
        _ui.H.Git.Overwritten.Insert(0, Commit("c04e1f9", "pushed meanwhile"));

        await form.CheckAgainCommand!.ExecuteAsync(null);

        Assert.Equal(1, _ui.H.Git.FetchCalls);
        Assert.Equal("newer-tip", form.Plan.ExpectedId);
        Assert.Equal(3, form.Rows.Count);
        Assert.Contains("newer-tip", form.Command);
    }

    [Fact]
    public async Task A_refused_push_offers_force_push_but_a_refusal_before_git_ran_does_not()
    {
        await OpenAsync();
        var snapshot = _ui.H.Sessions.Current!;

        var refused = OperationOutcome.Rejected("Push", "Push was refused", snapshot) with { Details = "! [rejected] main -> main (fetch first)" };
        Assert.Equal("Force push…", _ui.Remote.RefusedAction(refused)!.Label);
        Assert.Null(_ui.Remote.RefusedAction(OperationOutcome.Rejected("Push", "Nothing to push", snapshot)));
        Assert.Contains(PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace), item => item.Label == "Force push main to origin/main…");
    }
}
