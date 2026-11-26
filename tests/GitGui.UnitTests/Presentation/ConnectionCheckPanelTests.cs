using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>"Check connection" in the panel, busy with Cancel while it runs, and the mismatch it can reveal.</summary>
public sealed class ConnectionCheckPanelTests
{
    private readonly Ui _ui = new();

    private async Task<(DialogViewModel Dialog, IdentityPanelViewModel Panel)> OpenPanelAsync(params SavedIdentity[] saved)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        _ui.H.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]) { Identities = saved };
        await _ui.H.Open.StartAsync();
        await Ui.UntilAsync(() => !_ui.Identity.IsLoading);
        await _ui.Identity.WhenReadAsync();
        _ui.Identity.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
        return (_ui.Overlay.Dialog!, (IdentityPanelViewModel)_ui.Overlay.Dialog!.Body!);
    }

    [Fact]
    public async Task Checking_shows_the_account_and_nothing_runs_until_asked()
    {
        var (_, panel) = await OpenPanelAsync();
        var check = panel.Remotes[0].Check!;
        Assert.Empty(_ui.H.Identity.Checked);
        Assert.False(check.HasResult);

        await check.CheckCommand.ExecuteAsync(null);

        Assert.Equal(["origin"], _ui.H.Identity.Checked);
        Assert.Equal((true, "Authenticated as Test User"), (check.IsAccepted, check.ResultText));
        Assert.False(check.HasDetails);
    }

    [Fact]
    public async Task While_the_check_runs_the_window_is_busy_and_cancel_stops_it()
    {
        var (_, panel) = await OpenPanelAsync();
        var release = new TaskCompletionSource();
        _ui.H.Identity.CheckHook = token => release.Task.WaitAsync(token);
        var check = panel.Remotes[0].Check!;

        var running = check.CheckCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.H.Coordinator.IsBusy);
        Assert.Equal("Checking origin", _ui.H.Coordinator.ActiveOperation);
        Assert.Equal("Checking…", check.ButtonText);
        _ui.H.Coordinator.CancelActive();
        await running;

        Assert.False(_ui.H.Coordinator.IsBusy);
        Assert.True(check.IsRefused);
        Assert.StartsWith("The check was ", check.ResultText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_shows_the_output_and_a_named_account_that_is_not_the_authors_adds_the_callout()
    {
        var work = new SavedIdentity("work", "Test User", "test@example.com", []);
        var (dialog, panel) = await OpenPanelAsync(work);
        var check = panel.Remotes[0].Check!;

        _ui.H.Identity.Check = ConnectionCheck.Failed("The server refused the key id_ed25519.", "git@github.com: Permission denied (publickey).");
        await check.CheckCommand.ExecuteAsync(null);
        Assert.True(check.HasDetails);
        Assert.Empty(dialog.Callouts);

        _ui.H.Identity.Check = new ConnectionCheck(true, "octocat", "Authenticated as octocat");
        await check.CheckCommand.ExecuteAsync(null);
        await check.CheckCommand.ExecuteAsync(null);

        var callout = Assert.Single(dialog.Callouts);
        Assert.Equal((CalloutKind.Warn, "origin accepted the key as octocat, but this repository commits as work."), (callout.Kind, callout.Text));
    }

    [Fact]
    public async Task An_https_remote_says_a_sign_in_window_may_open_and_a_folder_has_no_check()
    {
        _ui.H.Identity.Identity = _ui.H.Identity.Identity with
        {
            Remotes =
            [
                FakeIdentity.Https("azure", "https://octocat@dev.azure.com/octocat/tools/_git/app", "manager"),
                new RemoteIdentity("disk", RemoteUrls.Parse(@"C:\backup\r.git"), null, null, null),
            ],
        };
        var (_, panel) = await OpenPanelAsync();

        Assert.Equal("Over HTTPS the credential helper may open its own sign-in window.", panel.Remotes[0].Check!.Note);
        Assert.False(panel.Remotes[1].CanCheck);
    }
}
