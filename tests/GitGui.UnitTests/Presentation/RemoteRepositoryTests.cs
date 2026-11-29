using GitGui.App.ViewModels;
using GitGui.Application.Abstractions;
using GitGui.Domain.App;
using GitGui.Domain.Hosting;
using GitGui.Domain.Identity;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Browsing an account's GitHub repositories from the Clone dialog.</summary>
public sealed class RemoteRepositoryTests
{
    private static readonly SavedIdentity Continuum = new("continuum", "continuum915", "continuum915@users.noreply.github.com",
        [new IdentityRoute("GitHub", "github.com-continuum", null)]);

    private static readonly SavedIdentity Https = new("work", "Work Me", "me@work.example", [new IdentityRoute("GitHub", null, "continuum915")]);

    private readonly Ui _ui = new();

    private async Task StartAsync(params SavedIdentity[] saved)
    {
        _ui.H.Git.State = new AppState(null, _recents) { Identities = saved };
        await _ui.H.Open.StartAsync();
        _ui.H.Identity.Check = new ConnectionCheck(true, "continuum915", "Authenticated as continuum915");
    }

    private CloneForm OpenBrowse()
    {
        var (_, form) = _ui.Create.CloneDialog();
        form.IsBrowsing = true;
        return form;
    }

    [Fact]
    public void Accounts_are_the_saved_identities_github_routes_and_clone_the_way_the_route_connects()
    {
        var accounts = HostingAccount.From(
        [
            Continuum,
            Https,
            new SavedIdentity("azure", "A", "a@example.com", [new IdentityRoute("Azure DevOps", null, "a")]), // not listable yet
            new SavedIdentity("blank", "B", "b@example.com", [new IdentityRoute("GitHub", " ", null)]),
        ]);
        var repository = FakeHostingApi.Repo("continuum915", "ledger");

        Assert.Equal(["continuum · GitHub via github.com-continuum", "work · GitHub as continuum915"], accounts.Select(account => account.Description));
        Assert.Equal("git@github.com-continuum:continuum915/ledger.git", accounts[0].CloneUrl(repository));
        Assert.Equal("https://continuum915@github.com/continuum915/ledger.git", accounts[1].CloneUrl(repository));
    }

    [Fact]
    public async Task An_ssh_account_is_named_by_githubs_greeting_and_lists_with_that_logins_stored_token()
    {
        await StartAsync(Continuum);

        var list = await _ui.H.RemoteRepositories.ListAsync(_ui.H.RemoteRepositories.Accounts[0]);

        Assert.Null(list.Problem);
        Assert.Equal(("github.com", "continuum915"), Assert.Single(_ui.H.Credentials.Filled));
        Assert.Equal(["token-continuum"], _ui.H.HostingApi.Tokens);
        Assert.Equal("continuum915", Assert.Single(_ui.H.Credentials.Approved).UserName);
        Assert.Equal("git@github.com-continuum:continuum915/gitapp-public.git", list.Repositories[0].CloneUrl);
        Assert.Contains("github.com-continuum", _ui.H.Identity.ResolvedHosts);
    }

    [Fact]
    public async Task An_https_account_asks_for_its_own_user_without_an_ssh_check()
    {
        await StartAsync(Https);

        var list = await _ui.H.RemoteRepositories.ListAsync(_ui.H.RemoteRepositories.Accounts[0]);

        Assert.Equal(4, list.Repositories.Count);
        Assert.Empty(_ui.H.Identity.Checked);
        Assert.Equal("https://continuum915@github.com/continuum915/ledger.git", list.Repositories[1].CloneUrl);
    }

    [Fact]
    public async Task A_refused_token_is_rejected_so_the_helper_asks_again_and_nothing_is_approved()
    {
        await StartAsync(Continuum);
        _ui.H.HostingApi.Listings.Clear();

        var list = await _ui.H.RemoteRepositories.ListAsync(_ui.H.RemoteRepositories.Accounts[0]);

        Assert.Equal("GitHub refused the stored sign-in for continuum915. Try again to sign in afresh.", list.Problem);
        Assert.Single(_ui.H.Credentials.Rejected);
        Assert.Empty(_ui.H.Credentials.Approved);
    }

    [Fact]
    public async Task A_token_for_another_account_is_not_used_to_list()
    {
        await StartAsync(Continuum);
        _ui.H.HostingApi.Listings["token-continuum"] = new HostedRepositoryListing("someone-else", [FakeHostingApi.Repo("someone-else", "x")]);

        var list = await _ui.H.RemoteRepositories.ListAsync(_ui.H.RemoteRepositories.Accounts[0]);

        Assert.Empty(list.Repositories);
        Assert.StartsWith("The stored GitHub sign-in is for someone-else, not continuum915.", list.Problem);
    }

    [Theory]
    [InlineData(false, "continuum915", "Permission denied (publickey).")]
    [InlineData(true, "continuum915/deploy-repo", "GitHub accepted the key for github.com-continuum but did not name an account (a deploy key?).")]
    public async Task An_ssh_check_that_names_no_account_says_why(bool accepted, string account, string expected)
    {
        await StartAsync(Continuum);
        _ui.H.Identity.Check = new ConnectionCheck(accepted, account, "Permission denied (publickey).");

        var list = await _ui.H.RemoteRepositories.ListAsync(_ui.H.RemoteRepositories.Accounts[0]);

        Assert.Equal(expected, list.Problem);
        Assert.Empty(_ui.H.Credentials.Filled);
    }

    [Fact]
    public async Task No_sign_in_from_the_helper_explains_that_listing_needs_one_even_over_ssh()
    {
        await StartAsync(Continuum);
        _ui.H.Credentials.Tokens.Clear();

        var list = await _ui.H.RemoteRepositories.ListAsync(_ui.H.RemoteRepositories.Accounts[0]);

        Assert.Equal("Git's credential helper gave no GitHub sign-in for continuum915. Listing repositories needs one, even when you clone over SSH.", list.Problem);
        Assert.Empty(_ui.H.HostingApi.Tokens);
    }

    [Fact]
    public async Task The_dialog_reads_nothing_until_browse_opens_and_choosing_a_row_fills_the_url_and_folder()
    {
        await StartAsync(Continuum);
        var (_, form) = _ui.Create.CloneDialog();
        Assert.Empty(_ui.H.HostingApi.Tokens);

        form.IsBrowsing = true;
        var browser = form.Browser!;
        await Ui.UntilAsync(() => browser.Rows.Count == 4);

        Assert.Equal(_ui.H.RemoteRepositories.Accounts[0], browser.Accounts.Account);
        Assert.Equal("4 repositories", browser.Status);
        browser.Selected = browser.Rows[1];
        Assert.Equal("git@github.com-continuum:continuum915/ledger.git", form.Url);
        Assert.Equal("ledger", form.FolderName);
        Assert.True(browser.Rows[1].IsPrivate);
        Assert.Equal("Updated 20 Nov 2026", browser.Rows[1].Updated[..19]);
    }

    [Fact]
    public async Task The_filter_matches_names_and_descriptions_and_counts_what_is_shown()
    {
        await StartAsync(Continuum);
        var browser = OpenBrowse().Browser!;
        await Ui.UntilAsync(() => browser.Rows.Count == 4);

        browser.Filter = "BOOKKEEPING";
        Assert.Equal(["continuum915/ledger"], browser.Rows.Select(row => row.FullName));
        Assert.Equal("1 of 4 repositories", browser.Status);

        browser.Filter = "site";
        Assert.Equal(["continuum915/old-site"], browser.Rows.Select(row => row.FullName));
    }

    [Fact]
    public async Task A_problem_is_shown_in_the_panel_and_refresh_reads_again()
    {
        await StartAsync(Continuum);
        _ui.H.Credentials.Tokens.Clear();
        var browser = OpenBrowse().Browser!;
        await Ui.UntilAsync(() => browser.HasProblem);
        Assert.Equal(string.Empty, browser.Status);

        _ui.H.Credentials.Tokens["continuum915"] = "token-continuum";
        await browser.RefreshCommand.ExecuteAsync(null);

        Assert.False(browser.HasProblem);
        Assert.Equal(4, browser.Rows.Count);
    }

    [Fact]
    public async Task Switching_account_while_reading_drops_the_earlier_answer_and_closing_cancels_the_read()
    {
        await StartAsync(Continuum, Https);
        var release = new TaskCompletionSource();
        var cancelled = false;
        _ui.H.HostingApi.Hook = async token =>
        {
            try
            {
                await release.Task.WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                throw;
            }
        };
        var browser = OpenBrowse().Browser!;
        await Ui.UntilAsync(() => _ui.H.HostingApi.Tokens.Count == 1);
        Assert.True(browser.IsLoading);

        browser.Accounts.Account = browser.Accounts.List[1];
        await Ui.UntilAsync(() => cancelled && _ui.H.HostingApi.Tokens.Count == 2);
        Assert.True(browser.IsLoading);

        browser.Dispose();
        await Ui.UntilAsync(() => _ui.H.HostingApi.Tokens.Count == 2);
        release.SetResult();
        Assert.Empty(browser.Rows);
    }

    [Fact]
    public async Task Without_a_saved_or_detected_github_account_the_panel_explains_how_to_add_one_and_reads_nothing()
    {
        await StartAsync(new SavedIdentity("azure", "A", "a@example.com", [new IdentityRoute("Azure DevOps", null, "a")]));

        var browser = OpenBrowse().Browser!;
        await Ui.UntilAsync(() => browser.Accounts.ShowsNoAccounts);

        Assert.Null(browser.Accounts.Account);
        Assert.Empty(_ui.H.Credentials.Filled);
    }

    [Fact]
    public async Task With_none_saved_browse_lists_the_detected_accounts_repositories_and_saving_keeps_the_list()
    {
        DetectContinuum();
        await StartAsync();
        var browser = OpenBrowse().Browser!;
        await Ui.UntilAsync(() => browser.Rows.Count == 4);

        var account = browser.Accounts.Account!;
        Assert.Equal("continuum915 (detected) · GitHub via github.com-continuum", account.Description);
        Assert.True(browser.Accounts.CanSave);
        Assert.Empty(_ui.H.SavedIdentities.Identities); // detection saves nothing

        await browser.Accounts.SaveCommand.ExecuteAsync(null);

        var saved = Assert.Single(_ui.H.SavedIdentities.Identities);
        Assert.Equal(("continuum915", "continuum915@users.noreply.github.com"), (saved.Label, saved.AuthorEmail));
        Assert.False(browser.Accounts.Account!.IsDetected);
        Assert.False(browser.Accounts.CanSave);
        Assert.Equal("Saved continuum915 as an identity.", browser.Accounts.Message);
        Assert.Equal(4, browser.Rows.Count); // the repositories were not read again
        Assert.Single(_ui.H.HostingApi.Tokens);
    }

    [Fact]
    public async Task A_detected_account_the_identity_rules_refuse_says_why_it_was_not_saved()
    {
        _ui.H.SshConfig.Hosts.Add(new SshConfigHost("github.com-nobody", ["~/.ssh/id_ed25519_nobody"])); // no repository names its author
        await StartAsync();
        var browser = OpenBrowse().Browser!;
        await Ui.UntilAsync(() => browser.Accounts.Account is not null);

        await browser.Accounts.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Not saved: Enter the email this identity commits with.", browser.Accounts.Message);
        Assert.True(browser.Accounts.Account!.IsDetected);
        Assert.Empty(_ui.H.SavedIdentities.Identities);
    }

    // ~/.ssh/config has the continuum alias, and a recent repository pushes through it as continuum915.
    private void DetectContinuum()
    {
        const string recent = @"C:\src\gitapp-public";
        _ui.H.SshConfig.Hosts.Add(new SshConfigHost("github.com-continuum", ["~/.ssh/id_ed25519_continuum"]));
        _ui.H.Git.AddRepository(recent, Harness.Status());
        _ui.H.Identity.ByPath[recent] = new RepositoryIdentity(
            new GitAuthor(FakeIdentity.Global("continuum915"), FakeIdentity.Global("continuum915@users.noreply.github.com")),
            [FakeIdentity.Ssh("origin", "git@github.com-continuum:continuum915/gitapp-public.git", "github.com-continuum", "ssh.github.com", 443, "~/.ssh/id_ed25519_continuum")],
            FakeIdentity.GitSsh);
        _recents = [recent];
    }

    private string[] _recents = [];

    [Fact]
    public void A_credential_never_shows_its_secret_when_printed() =>
        Assert.Equal("continuum915@github.com", new HostingCredential("github.com", "continuum915", "s3cret").ToString());
}
